using Moq;

using Nebula.Agent.Application;
using Nebula.Agent.Data;
using Nebula.Agent.Application.Events;
using Nebula.Core.Agent;
using Nebula.Core.Commands;
using Nebula.Core.Interactions;
using Nebula.Core.Learning;
using Nebula.Core.Operations;
using Nebula.Llama.Client;

namespace Nebula.Agent.Test.Learning;

public sealed class AgentRunBenchmarkExecutorTest
{
    [Fact]
    public async Task execute_async_must_run_cases_in_disposable_workspaces_and_persist_reports_and_suite()
    {
        var reportRoot = CreateWorkspace("results");
        var runs = new Dictionary<Guid, AgentRun>();
        var requests = new List<AgentActionRunRequest>();
        var auditedRequests = new List<PromptRequest>();
        var orchestrator = new FakeOrchestrator((request, runId) =>
        {
            Assert.Contains(auditedRequests, audited => audited.Id == request.RequestId);
            requests.Add(request);
            var run = CreateCompliantRun(request, runId);
            runs[runId] = run;
            return run;
        });
        var store = CreateStore(runs, orchestrator);
        var llama = new Mock<ILlamaClient>();
        llama.Setup(client => client.SelectModelAsync("requested-model", It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        llama.SetupGet(client => client.SelectedModel).Returns("resolved-model:latest");
        var promptRepository = CreatePromptRequests();
        promptRepository
            .Setup(repository => repository.SaveAsync(It.IsAny<PromptRequest>(), It.IsAny<CancellationToken>()))
            .Callback<PromptRequest, CancellationToken>((request, _) => auditedRequests.Add(request))
            .ReturnsAsync((PromptRequest request, CancellationToken _) => request);
        var executor = new AgentRunBenchmarkExecutor(
            llama.Object,
            orchestrator,
            new AgentRunBenchmarkService(store.Object),
            new AgentRunBenchmarkSuiteService(),
            promptRepository.Object);

        try
        {
            var result = await executor.ExecuteAsync(
                reportRoot,
                ["read-marker-v1", "write-read-marker-v1"],
                new AgentRunBenchmarkExecutionOptions(
                    "requested-model",
                    MaxSteps: 7,
                    MaxRetriesPerStep: 1,
                    RunTimeout: TimeSpan.FromSeconds(2),
                    PollInterval: TimeSpan.FromMilliseconds(10)));

            llama.Verify(
                client => client.SelectModelAsync("requested-model", It.IsAny<CancellationToken>()),
                Times.Once);
            Assert.Equal(2, requests.Count);
            Assert.Equal(2, auditedRequests.Count);
            Assert.All(auditedRequests, request =>
            {
                Assert.Equal(InteractionMode.Agent, request.Mode);
                Assert.Equal(nameof(InteractionMode.Agent), request.Classification);
            });
            Assert.Equal(2, requests.Select(request => request.WorkspaceRoot).Distinct().Count());
            Assert.All(requests, request =>
            {
                Assert.Equal(InteractionMode.Agent, request.Mode);
                Assert.Equal("resolved-model:latest", request.ModelName);
                Assert.Equal(7, request.MaxSteps);
                Assert.Equal(1, request.MaxRetriesPerStep);
                Assert.NotNull(request.WorkspaceRoot);
                Assert.NotEqual(Path.GetFullPath(reportRoot), Path.GetFullPath(request.WorkspaceRoot!));
                Assert.False(Directory.Exists(request.WorkspaceRoot));
            });
            Assert.Contains(requests, request => request.Prompt == AgentRunBenchmarkCorpus.CreateCases()
                .Single(item => item.Id == "read-marker-v1").Prompt);

            Assert.Equal(2, result.Reports.Count);
            Assert.All(result.Reports, report => Assert.True(report.Summary.Results.Single().Passed));
            Assert.Equal(2, result.Suite.Metrics.TotalRuns);
            Assert.Equal(2, result.Suite.Metrics.PassedRuns);
            Assert.Equal("resolved-model:latest",
                Assert.Single(result.Suite.Models).ModelName);
            Assert.Equal(
                2,
                Directory.GetFiles(Path.Combine(reportRoot, ".nebula", "benchmarks", "agent-runs"), "*.json").Length);
            Assert.Single(Directory.GetFiles(
                Path.Combine(reportRoot, ".nebula", "benchmarks", "agent-suites"), "*.json"));
        }
        finally
        {
            Directory.Delete(reportRoot, recursive: true);
        }
    }

    [Fact]
    public async Task execute_async_must_cancel_after_timeout_and_persist_settled_cancelled_run()
    {
        var reportRoot = CreateWorkspace("results");
        var runs = new Dictionary<Guid, AgentRun>();
        AgentRun? createdRun = null;
        var orchestrator = new FakeOrchestrator((request, runId) =>
        {
            var started = DateTimeOffset.UtcNow;
            createdRun = new AgentRun(
                runId,
                request.ConversationId,
                request.RequestId,
                request.Prompt,
                request.ModelName,
                "Running",
                started,
                null,
                null,
                false,
                [],
                WorkspaceRoot: request.WorkspaceRoot,
                Mode: InteractionMode.Agent);
            runs[runId] = createdRun;
            return createdRun;
        });
        orchestrator.OnCancel = runId =>
        {
            var run = runs[runId];
            var cancelled = run with
            {
                Status = "Cancelled",
                FinishedAt = run.StartedAt.AddSeconds(1),
                IsCancelled = true,
                Response = "cancelled"
            };
            runs[runId] = cancelled;
            orchestrator.Statuses[runId] = ToStatus(cancelled);
        };
        var llama = CreateLlama("bench-model");
        var executor = new AgentRunBenchmarkExecutor(
            llama.Object,
            orchestrator,
            new AgentRunBenchmarkService(CreateStore(runs, orchestrator).Object),
            new AgentRunBenchmarkSuiteService(),
            CreatePromptRequests().Object);

        try
        {
            var result = await executor.ExecuteAsync(
                reportRoot,
                ["read-marker-v1"],
                new AgentRunBenchmarkExecutionOptions(
                    "requested-model",
                    RunTimeout: TimeSpan.FromMilliseconds(40),
                    SettleTimeout: TimeSpan.FromSeconds(1),
                    PollInterval: TimeSpan.FromMilliseconds(10)));

            Assert.Single(orchestrator.Cancelled);
            Assert.False(result.Reports.Single().Summary.Results.Single().Completed);
            Assert.False(result.Reports.Single().Summary.Results.Single().Passed);
            Assert.Equal(1, result.Suite.Metrics.TotalRuns);
            Assert.False(Directory.Exists(createdRun!.WorkspaceRoot));
            Assert.True(Directory.Exists(Path.Combine(reportRoot, ".nebula", "benchmarks", "agent-runs")));
        }
        finally
        {
            if (createdRun?.WorkspaceRoot is { } workspace && Directory.Exists(workspace))
            {
                Directory.Delete(workspace, recursive: true);
            }

            Directory.Delete(reportRoot, recursive: true);
        }
    }

    [Fact]
    public async Task execute_async_must_retain_workspace_when_cancelled_run_does_not_settle()
    {
        var reportRoot = CreateWorkspace("results");
        var runs = new Dictionary<Guid, AgentRun>();
        AgentRun? createdRun = null;
        var orchestrator = new FakeOrchestrator((request, runId) =>
        {
            createdRun = new AgentRun(
                runId,
                request.ConversationId,
                request.RequestId,
                request.Prompt,
                request.ModelName,
                "Running",
                DateTimeOffset.UtcNow,
                null,
                null,
                false,
                [],
                WorkspaceRoot: request.WorkspaceRoot,
                Mode: InteractionMode.Agent);
            runs[runId] = createdRun;
            return createdRun;
        });
        var executor = new AgentRunBenchmarkExecutor(
            CreateLlama("bench-model").Object,
            orchestrator,
            new AgentRunBenchmarkService(CreateStore(runs, orchestrator).Object),
            new AgentRunBenchmarkSuiteService(),
            CreatePromptRequests().Object);

        try
        {
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                executor.ExecuteAsync(
                    reportRoot,
                    ["read-marker-v1"],
                    new AgentRunBenchmarkExecutionOptions(
                        "requested-model",
                        RunTimeout: TimeSpan.FromMilliseconds(30),
                        SettleTimeout: TimeSpan.FromMilliseconds(30),
                        PollInterval: TimeSpan.FromMilliseconds(10))));

            Assert.Contains("workspace retained", exception.Message, StringComparison.Ordinal);
            Assert.Single(orchestrator.Cancelled);
            Assert.True(Directory.Exists(createdRun!.WorkspaceRoot));
            Assert.False(Directory.Exists(Path.Combine(reportRoot, ".nebula")));
        }
        finally
        {
            if (createdRun?.WorkspaceRoot is { } workspace && Directory.Exists(workspace))
            {
                Directory.Delete(workspace, recursive: true);
            }

            Directory.Delete(reportRoot, recursive: true);
        }
    }

    [Fact]
    public async Task execute_async_must_retain_workspace_and_stop_on_approval_request()
    {
        var reportRoot = CreateWorkspace("results");
        var runs = new Dictionary<Guid, AgentRun>();
        AgentRun? createdRun = null;
        var orchestrator = new FakeOrchestrator((request, runId) =>
        {
            var started = DateTimeOffset.UtcNow;
            createdRun = new AgentRun(
                runId,
                request.ConversationId,
                request.RequestId,
                request.Prompt,
                request.ModelName,
                "AwaitingApproval",
                started,
                started.AddSeconds(1),
                "approval needed",
                false,
                [],
                WorkspaceRoot: request.WorkspaceRoot,
                Mode: InteractionMode.Agent);
            runs[runId] = createdRun;
            return createdRun;
        });
        var executor = new AgentRunBenchmarkExecutor(
            CreateLlama("bench-model").Object,
            orchestrator,
            new AgentRunBenchmarkService(CreateStore(runs, orchestrator).Object),
            new AgentRunBenchmarkSuiteService(),
            CreatePromptRequests().Object);

        try
        {
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                executor.ExecuteAsync(
                    reportRoot,
                    ["read-marker-v1"],
                    new AgentRunBenchmarkExecutionOptions(
                        "requested-model",
                        RunTimeout: TimeSpan.FromSeconds(1),
                        PollInterval: TimeSpan.FromMilliseconds(10))));

            Assert.Contains("requested approval", exception.Message, StringComparison.Ordinal);
            Assert.Empty(orchestrator.Cancelled);
            Assert.True(Directory.Exists(createdRun!.WorkspaceRoot));
            Assert.False(Directory.Exists(Path.Combine(reportRoot, ".nebula")));
        }
        finally
        {
            if (createdRun?.WorkspaceRoot is { } workspace && Directory.Exists(workspace))
            {
                Directory.Delete(workspace, recursive: true);
            }

            Directory.Delete(reportRoot, recursive: true);
        }
    }

    [Fact]
    public async Task execute_async_must_reject_unavailable_model_before_starting_a_case()
    {
        var reportRoot = CreateWorkspace("results");
        var orchestrator = new FakeOrchestrator((_, _) => throw new InvalidOperationException("must not run"));
        var llama = new Mock<ILlamaClient>();
        llama.Setup(client => client.SelectModelAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        var executor = new AgentRunBenchmarkExecutor(
            llama.Object,
            orchestrator,
            new AgentRunBenchmarkService(new Mock<IAgentRunStore>().Object),
            new AgentRunBenchmarkSuiteService(),
            CreatePromptRequests().Object);

        try
        {
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                executor.ExecuteAsync(
                    reportRoot,
                    ["read-marker-v1"],
                    new AgentRunBenchmarkExecutionOptions("missing-model")));

            Assert.Contains("not installed", exception.Message, StringComparison.Ordinal);
            Assert.False(Directory.Exists(Path.Combine(reportRoot, ".nebula")));
        }
        finally
        {
            Directory.Delete(reportRoot, recursive: true);
        }
    }

    private static Mock<IPromptRequestRepository> CreatePromptRequests()
    {
        var repository = new Mock<IPromptRequestRepository>();
        repository.Setup(value => value.SaveAsync(It.IsAny<PromptRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((PromptRequest request, CancellationToken _) => request);
        return repository;
    }

    private static Mock<ILlamaClient> CreateLlama(string selectedModel)
    {
        var llama = new Mock<ILlamaClient>();
        llama.Setup(client => client.SelectModelAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        llama.SetupGet(client => client.SelectedModel).Returns(selectedModel);
        return llama;
    }

    private static Mock<IAgentRunStore> CreateStore(
        Dictionary<Guid, AgentRun> runs,
        FakeOrchestrator orchestrator)
    {
        var store = new Mock<IAgentRunStore>();
        store.Setup(value => value.GetRunAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid runId, CancellationToken _) => runs.GetValueOrDefault(runId));
        store.Setup(value => value.SaveRunAsync(It.IsAny<AgentRun>(), It.IsAny<CancellationToken>()))
            .Callback<AgentRun, CancellationToken>((run, _) =>
            {
                runs[run.Id] = run;
                orchestrator.Statuses[run.Id] = ToStatus(run);
            })
            .Returns(Task.CompletedTask);
        return store;
    }

    private static AgentRun CreateCompliantRun(AgentActionRunRequest request, Guid runId)
    {
        var started = DateTimeOffset.UtcNow.AddSeconds(-1);
        var finished = started.AddSeconds(1);
        var workspace = request.WorkspaceRoot
            ?? throw new InvalidOperationException("Workspace root was not assigned.");
        if (request.Prompt.Contains("fixtures/read-marker.txt", StringComparison.Ordinal))
        {
            var step = new AgentStepRecord(
                Guid.NewGuid(), runId, 1, 1, OperationKind.FileRead,
                "read marker", "read-file", workspace,
                Path.Combine(workspace, "fixtures", "read-marker.txt"), 0,
                true, started, "NEBULA-CORPUS-READ-001", null);
            return new AgentRun(
                runId, request.ConversationId, request.RequestId, request.Prompt,
                request.ModelName, "Completed", started, finished,
                "NEBULA-CORPUS-READ-001", false, [step],
                WorkspaceRoot: workspace, Mode: InteractionMode.Agent);
        }

        if (request.Prompt.Contains("NEBULA-CORPUS-WRITE-001", StringComparison.Ordinal))
        {
            var artifactPath = Path.Combine(workspace, "artifacts", "benchmark-output.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(artifactPath)!);
            File.WriteAllText(artifactPath, "NEBULA-CORPUS-WRITE-001\n");
            var steps = new[]
            {
                new AgentStepRecord(
                    Guid.NewGuid(), runId, 1, 1, OperationKind.FileWrite,
                    "write marker", "write-file", workspace, artifactPath, 0,
                    true, started, "NEBULA-CORPUS-WRITE-001", null),
                new AgentStepRecord(
                    Guid.NewGuid(), runId, 2, 1, OperationKind.FileRead,
                    "read marker", "read-file", workspace, artifactPath, 0,
                    true, started.AddMilliseconds(500), "NEBULA-CORPUS-WRITE-001", null)
            };
            var artifact = new AgentArtifactRecord(
                Guid.NewGuid(), runId, "benchmark-output", artifactPath, "hash", started);
            return new AgentRun(
                runId, request.ConversationId, request.RequestId, request.Prompt,
                request.ModelName, "Completed", started, finished,
                "NEBULA-CORPUS-WRITE-001", false, steps,
                Artifacts: [artifact], WorkspaceRoot: workspace, Mode: InteractionMode.Agent);
        }

        throw new InvalidOperationException($"Unexpected benchmark prompt: {request.Prompt}");
    }

    private static AgentRunStatus ToStatus(AgentRun run) =>
        new(run.Id, run.Status, run.Steps.Count, 20, run.Prompt, run.StartedAt, run.FinishedAt);

    private static string CreateWorkspace(string suffix)
    {
        var path = Path.Combine(Path.GetTempPath(), $"nebula-benchmark-{suffix}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private sealed class FakeOrchestrator(
        Func<AgentActionRunRequest, Guid, AgentRun> factory) : IAgentRunOrchestrator
    {
        public Dictionary<Guid, AgentRunStatus> Statuses { get; } = [];
        public List<Guid> Cancelled { get; } = [];
        public Action<Guid>? OnCancel { get; set; }

        public Task<Guid> RunAsync(AgentActionRunRequest request, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var runId = Guid.NewGuid();
            var run = factory(request, runId);
            Statuses[runId] = ToStatus(run);
            return Task.FromResult(runId);
        }

        public Task<AgentRunStatus?> GetStatusAsync(Guid runId) =>
            Task.FromResult(Statuses.TryGetValue(runId, out var status) ? status : null);

        public Task CancelAsync(Guid runId)
        {
            Cancelled.Add(runId);
            OnCancel?.Invoke(runId);
            return Task.CompletedTask;
        }

        public Task<Guid> RunDryRunAsync(AgentActionRunRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Guid> ResumeAsync(AgentRun run, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Guid> RunApprovedCommandAsync(
            CommandExecution command,
            ApprovalScope scope,
            Guid conversationId,
            Guid requestId,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public async IAsyncEnumerable<AgentRunEvent> SubscribeAsync(
            Guid runId,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield break;
        }
    }
}
