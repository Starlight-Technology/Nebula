using Moq;

using Nebula.Agent.Application;
using Nebula.Core.Agent;
using Nebula.Core.Computer;
using Nebula.Core.Learning;
using Nebula.Core.Memory;
using Nebula.Core.Projects;
using Nebula.Core.Safety;
using Nebula.Services.Learning;
using Nebula.Services.Memory;

namespace Nebula.Agent.Test.Learning;

public sealed class NebulaPhase18Test
{
    [Fact]
    public async Task exploratory_research_produces_tagged_claims_and_primary_sources()
    {
        var results = new[]
        {
            new SearchResult(
                "Dependency injection in .NET",
                "https://learn.microsoft.com/dotnet/core/extensions/dependency-injection",
                "Dependency injection container service lifetime",
                0.9),
            new SearchResult(
                "Dependency injection guide",
                "https://docs.python.org/3/library/dependency-injection.html",
                "Dependency injection container service lifetime",
                0.85)
        };
        var service = new NebulaExploratoryResearchService(
            new FakeSearch(results),
            new FakeFetcher(),
            new FakeExtractor(),
            new FixedTimeProvider(DateTimeOffset.Parse("2026-12-10T12:00:00Z")));

        var result = await service.ExploreAsync(new ExploratoryResearchRequest(
            "dependency injection container service lifetime",
            MaxCycles: 2,
            MaxSourcesPerCycle: 2,
            PreferRecentSources: true));

        Assert.True(result.Success);
        Assert.NotEmpty(result.Cycles);
        Assert.Contains(result.Claims, claim => claim.Kind == NebulaClaimKind.Observation);
        Assert.Contains(result.Claims, claim =>
            claim.Kind is NebulaClaimKind.Inference or NebulaClaimKind.ConfirmedFact);
        Assert.Contains(result.Claims, claim =>
            claim.SourceUrl?.Contains("learn.microsoft.com", StringComparison.Ordinal) == true);
        Assert.Equal("answer_found", result.StopReason);
    }

    [Fact]
    public async Task knowledge_evaluator_flags_missing_source_stale_and_contradiction()
    {
        var now = DateTimeOffset.UtcNow;
        var stale = new KnowledgeItem
        {
            Id = Guid.NewGuid(),
            Title = "Old tip",
            Topic = "cache",
            Content = "cache",
            SourceUrl = string.Empty,
            LastSeenAt = now.AddDays(-120),
            ConfidenceScore = 0.2,
            FinalScore = 0.2,
            IsValidated = true
        };
        var left = CreateItem("Feature flag", "feature is enabled");
        var right = CreateItem("Feature flag", "feature is not enabled");
        var evaluator = new NebulaKnowledgeEvaluator(new InMemoryKnowledgeStore());

        var report = await evaluator.EvaluateAsync(
        [
            new KnowledgeLookupResult(stale, [], [], []),
            left,
            right
        ]);

        Assert.Contains(report.Issues, issue => issue.Kind == NebulaKnowledgeIssueKind.MissingSource);
        Assert.Contains(report.Issues, issue => issue.Kind == NebulaKnowledgeIssueKind.Stale);
        Assert.Contains(report.Issues, issue => issue.Kind == NebulaKnowledgeIssueKind.LowConfidence);
        Assert.Contains(report.Issues, issue => issue.Kind == NebulaKnowledgeIssueKind.Contradiction);
        Assert.False(report.IsHealthy);
    }

    [Fact]
    public async Task experiment_lab_writes_script_and_runs_isolated_profile()
    {
        var root = Path.Combine(Path.GetTempPath(), $"nebula-lab-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var computers = new FakeComputerService(root);
            var supervisor = new FakeProcessSupervisor();
            var knowledge = new InMemoryKnowledgeStore();
            var service = new NebulaExperimentLabService(
                computers,
                supervisor,
                knowledge,
                new FixedTimeProvider(DateTimeOffset.Parse("2026-12-10T12:00:00Z")));

            var result = await service.RunAsync("operator", new NebulaExperimentLabRequest(
                "sample",
                "the script prints ok",
                "python",
                "print('ok')",
                TimeoutSeconds: 5,
                MaxDiskMb: 16,
                Variables: "input=ok",
                Environment: "python=container"));

            Assert.True(result.Success);
            Assert.True(result.Experiment.Isolated);
            Assert.Equal(VerificationKind.SafeExecution, result.Experiment.VerificationKind);
            Assert.Equal("the script prints ok", result.Experiment.Hypothesis);
            Assert.Equal("input=ok", result.Experiment.Variables);
            Assert.Contains("declared=python=container", result.Experiment.Environment);
            Assert.NotNull(result.Experiment.Reproducibility);
            Assert.True(File.Exists(Path.Combine(result.ArtifactDirectory, "experiment.py")));
            Assert.NotNull(supervisor.LastComputer);
            Assert.Equal(NebulaComputerProfile.IsolatedLab, supervisor.LastComputer!.Profile);
            Assert.False(supervisor.LastComputer.Capabilities.NetworkEnabled);
            Assert.Equal(16, supervisor.LastComputer.Limits.MaxDiskMb);
            var saved = await knowledge.FindDetailsAsync("sample", minimumScore: 0);
            Assert.Single(saved);
            Assert.Equal(result.Experiment.Id, saved[0].Experiments[0].Id);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task feedback_records_audit_and_preference()
    {
        var store = new InMemoryNebulaFeedbackStore();
        var memoryStore = new InMemoryUserMemoryStore();
        var userMemory = new UserMemoryService(
            memoryStore,
            new Mock<ILogger>().Object);
        var service = new NebulaFeedbackService(store, userMemory);
        var target = Guid.NewGuid();

        var result = await service.RecordAsync(
            "operator",
            NebulaFeedbackTargetKind.AgentResponse,
            target,
            NebulaFeedbackAction.MarkNotUseful,
            "Resposta repetitiva.");

        Assert.True(result.Success);
        Assert.Contains("preferencia", result.Entry!.AppliedEffect);
        var recent = await service.GetRecentAsync("operator");
        Assert.Single(recent);
        Assert.Equal(target, recent[0].TargetId);

        var invalid = await service.RecordAsync(
            "operator",
            NebulaFeedbackTargetKind.KnowledgeItem,
            Guid.NewGuid(),
            NebulaFeedbackAction.Correct);
        Assert.False(invalid.Success);
    }

    [Fact]
    public async Task self_improvement_creates_branch_applies_patch_and_runs_tests()
    {
        var root = Path.Combine(Path.GetTempPath(), $"nebula-self-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var git = new Mock<IGitService>();
            git.Setup(service => service.GetStatusAsync(root, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new GitStatusResult(true, "main", false, [], [], [], null));
            git.Setup(service => service.CreateBranchAsync(
                    root,
                    "nebula/self-improvement/sample",
                    true,
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(new GitBranchCreateResult(
                    true,
                    "nebula/self-improvement/sample",
                    "main",
                    null));
            var patches = new Mock<IPlannedPatchApplier>();
            patches.Setup(applier => applier.ApplyAsync(
                    It.IsAny<PlannedPatchRequest>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(new PlannedPatchResult(true, null, ["src/a.cs"]));
            var tests = new Mock<ITestRunnerService>();
            tests.Setup(runner => runner.RunAllTestsAsync(
                    root,
                    TestFramework.DotNet,
                    0,
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(new TestRunResult(
                    true, 1, 1, 0, 0, 0.1, [], "ok", null));
            var service = new NebulaSelfImprovementService(git.Object, patches.Object, tests.Object);

            var result = await service.ProposeAsync(new NebulaSelfImprovementRequest(
                root,
                "sample",
                "Reduce duplication.",
                [new PlannedPatchFile("src/a.cs", "class A {}")],
                TestFramework.DotNet,
                BranchName: "nebula/self-improvement/sample",
                RunTests: true,
                DryRun: false));

            Assert.True(result.Success);
            Assert.Equal(NebulaSelfImprovementStatus.TestsPassed, result.Status);
            Assert.Equal("nebula/self-improvement/sample", result.BranchName);
            Assert.Equal("main", result.PreviousBranch);
            Assert.Contains("src/a.cs", result.ChangedFiles);
            git.Verify(service => service.CreateBranchAsync(
                root,
                "nebula/self-improvement/sample",
                true,
                It.IsAny<CancellationToken>()), Times.Once);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task self_improvement_dry_run_does_not_touch_git()
    {
        var root = Path.Combine(Path.GetTempPath(), $"nebula-self-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var git = new Mock<IGitService>();
            git.Setup(service => service.GetStatusAsync(root, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new GitStatusResult(true, "main", false, [], [], [], null));
            var service = new NebulaSelfImprovementService(
                git.Object,
                new Mock<IPlannedPatchApplier>().Object,
                new Mock<ITestRunnerService>().Object);

            var result = await service.ProposeAsync(new NebulaSelfImprovementRequest(
                root,
                "sample",
                "Preview only.",
                [new PlannedPatchFile("src/a.cs", "class A {}")]));

            Assert.True(result.Success);
            Assert.Equal(NebulaSelfImprovementStatus.Proposed, result.Status);
            git.Verify(service => service.CreateBranchAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()), Times.Never);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task self_improvement_rejects_branch_outside_generated_prefix()
    {
        var root = Path.Combine(Path.GetTempPath(), $"nebula-self-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var service = new NebulaSelfImprovementService(
                new Mock<IGitService>().Object,
                new Mock<IPlannedPatchApplier>().Object,
                new Mock<ITestRunnerService>().Object);

            var result = await service.ProposeAsync(new NebulaSelfImprovementRequest(
                root,
                "sample",
                "Reject unsafe branch.",
                [new PlannedPatchFile("src/a.cs", "class A {}")],
                BranchName: "main"));

            Assert.False(result.Success);
            Assert.Contains("branch", result.Error, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task prompt_benchmark_scores_and_persists_versioned_prompts()
    {
        var root = Path.Combine(Path.GetTempPath(), $"nebula-bench-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var runner = new FakeBenchmarkRunner("alpha beta");
            var service = new NebulaPromptBenchmarkService(
                runner,
                new FixedTimeProvider(DateTimeOffset.Parse("2026-12-10T12:00:00Z")));
            var variants = new[]
            {
                new PromptVariant("v1", "v1", "Answer briefly.", DateTimeOffset.UtcNow)
            };
            var cases = new[]
            {
                new PromptBenchmarkCase("case", "What?", ["alpha", "beta"], ["gamma"])
            };

            var run = await service.RunAsync(root, variants, cases);
            Assert.Equal(1, run.AverageScore);
            Assert.NotNull(run.BestVariant(variants));
            Assert.True(Directory.Exists(Path.Combine(root, ".nebula", "benchmarks")));

            var registry = new NebulaPromptVersionRegistry(
                new FixedTimeProvider(DateTimeOffset.Parse("2026-12-10T12:00:00Z")));
            var version = await registry.RegisterAsync(root, "planner", "Plan it.");
            var versions = await registry.ListAsync(root);
            Assert.Contains(versions, item => item.Id == version.Id);
            var rollback = await registry.RollbackAsync(root, version.Id);
            Assert.Equal(version.Id, rollback!.Id);
            Assert.True(File.Exists(Path.Combine(root, ".nebula", "prompts", "active.json")));
            Assert.Contains(version.Id, await File.ReadAllTextAsync(
                Path.Combine(root, ".nebula", "prompts", "active.json")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void fine_tuning_policy_requires_curated_data_and_benchmark()
    {
        Assert.False(FineTuningPolicy.Evaluate(false, false, false, true).Allowed);
        Assert.False(FineTuningPolicy.Evaluate(true, true, false, true).Allowed);
        Assert.False(FineTuningPolicy.Evaluate(true, true, true, false).Allowed);
        Assert.True(FineTuningPolicy.Evaluate(true, true, true, true).Allowed);
        Assert.True(FineTuningPolicy.Evaluate(false, true, true, false).Allowed);
    }

    private static KnowledgeLookupResult CreateItem(string topic, string fact)
    {
        var item = new KnowledgeItem
        {
            Id = Guid.NewGuid(),
            Title = topic,
            Topic = topic,
            Content = fact,
            SourceUrl = "https://example.com/source",
            LastSeenAt = DateTimeOffset.UtcNow,
            ConfidenceScore = 0.9,
            FinalScore = 0.9,
            IsValidated = true
        };
        return new KnowledgeLookupResult(
            item,
            [new KnowledgeSource { KnowledgeItemId = item.Id, Url = "https://example.com/source" }],
            [],
            [
                new KnowledgeFact
                {
                    KnowledgeItemId = item.Id,
                    Fact = fact,
                    Confidence = 0.9,
                    SourceUrl = "https://example.com/source",
                    ClaimKind = NebulaClaimKind.ConfirmedFact
                }
            ]);
    }

    private sealed class FakeSearch(params SearchResult[] results) : IWebSearchOrchestrator
    {
        public Task<IReadOnlyList<SearchResult>> SearchAsync(
            string query,
            int maxResults,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<SearchResult>>(results.Take(maxResults).ToList());
    }

    private sealed class FakeFetcher : IPageFetcher
    {
        public Task<PageContent> FetchAsync(string url, CancellationToken cancellationToken) =>
            Task.FromResult(new PageContent(
                url,
                $"<html><body>{url}</body></html>",
                DateTimeOffset.Parse("2026-12-10T12:00:00Z")));
    }

    private sealed class FakeExtractor : IContentExtractor
    {
        public ExtractedContent Extract(PageContent page) =>
            new(
                page.Url,
                "Dependency injection",
                "Dependency injection container service lifetime applies to public APIs.",
                []);
    }

    private sealed class FakeBenchmarkRunner(string response) : IPromptBenchmarkRunner
    {
        public Task<string> RunPromptAsync(
            string prompt,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(response);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FakeComputerService(string root) : INebulaComputerService
    {
        public Task<NebulaComputer> GetOrCreateAsync(
            string userId,
            string? hostWorkspaceRoot = null,
            NebulaComputerProfile? profile = null,
            CancellationToken cancellationToken = default)
        {
            var selected = profile ?? NebulaComputerProfile.IsolatedLab;
            return Task.FromResult(new NebulaComputer(
                Guid.NewGuid(),
                userId,
                selected,
                root,
                Path.Combine(root, "projects"),
                Path.Combine(root, "tmp"),
                Path.Combine(root, "config"),
                null,
                [],
                NebulaComputerCapabilities.For(selected),
                NebulaComputerLimits.DefaultFor(selected),
                DateTimeOffset.UtcNow));
        }

        public bool IsInsideComputer(NebulaComputer computer, string candidatePath) =>
            PathContainment.IsUnder(candidatePath, computer.HomeRoot);

        public string ResolveInsideComputer(NebulaComputer computer, string relativePath) =>
            Path.Combine(computer.HomeRoot, relativePath);

        public Task DeleteAsync(string userId, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class FakeProcessSupervisor : INebulaComputerProcessSupervisor
    {
        public NebulaComputer? LastComputer { get; private set; }

        public Task<NebulaComputerProcessResult> RunAsync(
            NebulaComputer computer,
            NebulaComputerProcessRequest request,
            CancellationToken cancellationToken = default)
        {
            LastComputer = computer;
            return Task.FromResult(new NebulaComputerProcessResult(
                Guid.NewGuid(),
                request.Command,
                request.WorkingDirectory ?? computer.HomeRoot,
                NebulaComputerProcessState.Completed,
                0,
                "ok",
                string.Empty,
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow));
        }

        public IReadOnlyList<NebulaComputerProcessInfo> GetRunning(Guid computerId) => [];

        public Task StopAsync(Guid processId) => Task.CompletedTask;
    }
}
