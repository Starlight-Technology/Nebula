using Nebula.Core.Learning;

namespace Nebula.Agent.Test.Learning;

public sealed class AgentRunBenchmarkSuiteEvaluatorTest
{
    [Fact]
    public void summarize_must_deduplicate_runs_using_latest_report_and_group_by_case_and_model()
    {
        var olderReportId = Guid.Parse("00000000-0000-0000-0000-000000000010");
        var newerReportId = Guid.Parse("00000000-0000-0000-0000-000000000020");
        var runA = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var runB = Guid.Parse("00000000-0000-0000-0000-000000000002");
        var runC = Guid.Parse("00000000-0000-0000-0000-000000000003");
        var started = DateTimeOffset.Parse("2026-12-18T10:00:00Z");
        var older = Report(
            olderReportId,
            started,
            Result("write", runB, "model-b", true, false, 0.5, 4, 2, 1, 1,
                TimeSpan.FromMinutes(4), ["failed"], []),
            Result("read", runA, "model-a", true, true, 1, 3, 0, 0, 0,
                TimeSpan.FromMinutes(5), [], []));
        var newer = Report(
            newerReportId,
            started.AddMinutes(10),
            Result("read", runC, "model-b", false, false, 0.25, 0, 0, 0, 0,
                null, ["incomplete"], []),
            Result("read", runA, "model-a", true, true, 0.75, 2, 1, 0, 0,
                TimeSpan.FromMinutes(1), [], ["Review read output."]));

        var suite = AgentRunBenchmarkSuiteEvaluator.Summarize(
            [newer, older], Guid.NewGuid(), started.AddMinutes(20));

        Assert.Equal(AgentRunBenchmarkSuiteEvaluator.SchemaVersion, suite.SchemaVersion);
        Assert.Equal(2, suite.SourceReportCount);
        Assert.Equal(1, suite.DuplicateEvaluationCount);
        Assert.Equal(new[] { olderReportId, newerReportId }, suite.SourceReportIds);
        Assert.Equal(3, suite.Metrics.TotalRuns);
        Assert.Equal(2, suite.Metrics.CompletedRuns);
        Assert.Equal(1, suite.Metrics.PassedRuns);
        Assert.Equal(2d / 3d, suite.Metrics.CompletionRate, 12);
        Assert.Equal(1d / 3d, suite.Metrics.PassRate, 12);
        Assert.Equal(0.5, suite.Metrics.AverageQualityScore);
        Assert.Equal(2, suite.Metrics.AverageActionCount);
        Assert.Equal(1, suite.Metrics.AverageRetryCount);
        Assert.Equal(1, suite.Metrics.BlockedActionCount);
        Assert.Equal(1, suite.Metrics.ApprovalRequestCount);
        Assert.Equal(1, suite.Metrics.RequiresHumanReviewCount);
        Assert.Equal(TimeSpan.FromMinutes(2.5), suite.Metrics.AverageDuration);
        Assert.Equal(new[] { runA, runC, runB }, suite.Results.Select(result => result.RunId));

        var read = Assert.Single(suite.Cases, item => item.CaseId == "read");
        Assert.Equal(2, read.Metrics.TotalRuns);
        Assert.Equal(1, read.Metrics.CompletedRuns);
        Assert.Equal(1, read.Metrics.PassedRuns);
        Assert.Equal(0.5, read.Metrics.CompletionRate);
        Assert.Equal(0.5, read.Metrics.PassRate);
        Assert.Equal(1, read.Metrics.RequiresHumanReviewCount);
        Assert.Equal(TimeSpan.FromMinutes(1), read.Metrics.AverageDuration);

        var write = Assert.Single(suite.Cases, item => item.CaseId == "write");
        Assert.Equal(1, write.Metrics.TotalRuns);
        Assert.Equal(0, write.Metrics.PassedRuns);

        Assert.Equal(new[] { "model-a", "model-b" }, suite.Models.Select(item => item.ModelName));
        var modelB = Assert.Single(suite.Models, item => item.ModelName == "model-b");
        Assert.Equal(2, modelB.Metrics.TotalRuns);
        Assert.Equal(0.375, modelB.Metrics.AverageQualityScore);
        Assert.Equal(2, modelB.Metrics.AverageActionCount);
        Assert.Equal(TimeSpan.FromMinutes(4), modelB.Metrics.AverageDuration);
    }

    [Fact]
    public void summarize_must_return_zero_metrics_when_no_reports_exist()
    {
        var now = DateTimeOffset.Parse("2026-12-18T10:00:00Z");

        var suite = AgentRunBenchmarkSuiteEvaluator.Summarize([], Guid.NewGuid(), now);

        Assert.Equal(0, suite.SourceReportCount);
        Assert.Equal(0, suite.DuplicateEvaluationCount);
        Assert.Empty(suite.SourceReportIds);
        Assert.Empty(suite.Results);
        Assert.Empty(suite.Cases);
        Assert.Empty(suite.Models);
        Assert.Equal(0, suite.Metrics.TotalRuns);
        Assert.Equal(0, suite.Metrics.CompletionRate);
        Assert.Equal(0, suite.Metrics.PassRate);
        Assert.Null(suite.Metrics.AverageDuration);
    }

    [Fact]
    public void summarize_must_reject_tampered_summary_and_schema_or_id_violations()
    {
        var report = ValidReport(out _);
        var tampered = report with
        {
            Summary = report.Summary with { PassedRuns = report.Summary.PassedRuns + 1 }
        };

        Assert.Throws<InvalidDataException>(() => AgentRunBenchmarkSuiteEvaluator.Summarize(
            [tampered], Guid.NewGuid(), DateTimeOffset.UtcNow));
        Assert.Throws<InvalidDataException>(() => AgentRunBenchmarkSuiteEvaluator.Summarize(
            [report with { SchemaVersion = 2 }], Guid.NewGuid(), DateTimeOffset.UtcNow));
        Assert.Throws<InvalidDataException>(() => AgentRunBenchmarkSuiteEvaluator.Summarize(
            [report, report], Guid.NewGuid(), DateTimeOffset.UtcNow));
        Assert.Throws<InvalidDataException>(() => AgentRunBenchmarkSuiteEvaluator.Summarize(
            [report with { Id = Guid.Empty }], Guid.NewGuid(), DateTimeOffset.UtcNow));
    }

    [Fact]
    public void summarize_must_reject_inconsistent_results_and_excessive_case_counts()
    {
        var now = DateTimeOffset.Parse("2026-12-18T10:00:00Z");
        var runId = Guid.NewGuid();
        var passedWithoutFailures = new AgentRunBenchmarkResult(
            "read", runId, "local", true, false, 0.5, 1, 0, 0, 0, null,
            [], [], false);
        Assert.Throws<InvalidDataException>(() => AgentRunBenchmarkSuiteEvaluator.Summarize(
            [Report(Guid.NewGuid(), now, passedWithoutFailures)], Guid.NewGuid(), now));

        var reviewMismatch = new AgentRunBenchmarkResult(
            "read", runId, "local", true, true, 1, 1, 0, 0, 0, null,
            [], ["Review."], false);
        Assert.Throws<InvalidDataException>(() => AgentRunBenchmarkSuiteEvaluator.Summarize(
            [Report(Guid.NewGuid(), now, reviewMismatch)], Guid.NewGuid(), now));

        var duplicateRun = Result("read", runId, "local", true, true, 1, 1,
            0, 0, 0, null, [], []);
        Assert.Throws<InvalidDataException>(() => AgentRunBenchmarkSuiteEvaluator.Summarize(
            [Report(Guid.NewGuid(), now, duplicateRun, duplicateRun)],
            Guid.NewGuid(), now));

        var excessive = Enumerable.Range(0, AgentRunBenchmarkSuiteEvaluator.MaximumResultsPerReport + 1)
            .Select(index => Result("read", Guid.NewGuid(), "local", true, true, 1,
                1, 0, 0, 0, null, [], []))
            .ToArray();
        Assert.Throws<InvalidDataException>(() => AgentRunBenchmarkSuiteEvaluator.Summarize(
            [Report(Guid.NewGuid(), now, excessive)], Guid.NewGuid(), now));
    }

    [Fact]
    public void validate_suite_report_must_reject_tampered_metrics_groups_and_duplicate_runs()
    {
        var now = DateTimeOffset.Parse("2026-12-18T10:00:00Z");
        var report = ValidReport(out _);
        var suite = AgentRunBenchmarkSuiteEvaluator.Summarize(
            [report], Guid.NewGuid(), now);
        AgentRunBenchmarkSuiteEvaluator.ValidateSuiteReport(suite);

        var tamperedMetrics = suite with
        {
            Metrics = suite.Metrics with { PassedRuns = suite.Metrics.PassedRuns + 1 }
        };
        Assert.Throws<InvalidDataException>(() =>
            AgentRunBenchmarkSuiteEvaluator.ValidateSuiteReport(tamperedMetrics));

        var tamperedCase = suite with
        {
            Cases = [suite.Cases[0] with
            {
                Metrics = suite.Cases[0].Metrics with { TotalRuns = 99 }
            }]
        };
        Assert.Throws<InvalidDataException>(() =>
            AgentRunBenchmarkSuiteEvaluator.ValidateSuiteReport(tamperedCase));

        var tamperedModel = suite with
        {
            Models = [suite.Models[0] with { ModelName = "other-model" }]
        };
        Assert.Throws<InvalidDataException>(() =>
            AgentRunBenchmarkSuiteEvaluator.ValidateSuiteReport(tamperedModel));

        var repeatedRun = suite with { Results = [suite.Results[0], suite.Results[0]] };
        Assert.Throws<InvalidDataException>(() =>
            AgentRunBenchmarkSuiteEvaluator.ValidateSuiteReport(repeatedRun));

        var mismatchedSourceIds = suite with { SourceReportCount = 2 };
        Assert.Throws<InvalidDataException>(() =>
            AgentRunBenchmarkSuiteEvaluator.ValidateSuiteReport(mismatchedSourceIds));
    }

    [Fact]
    public void summarize_must_bound_case_and_model_groups_per_suite()
    {
        var now = DateTimeOffset.Parse("2026-12-18T10:00:00Z");
        var first = Enumerable.Range(0, 51)
            .Select(index => Result($"case-a-{index:D2}", Guid.NewGuid(), "local",
                true, true, 1, 1, 0, 0, 0, null, [], []))
            .ToArray();
        var second = Enumerable.Range(0, 51)
            .Select(index => Result($"case-b-{index:D2}", Guid.NewGuid(), "local",
                true, true, 1, 1, 0, 0, 0, null, [], []))
            .ToArray();

        var exception = Assert.Throws<InvalidDataException>(() =>
            AgentRunBenchmarkSuiteEvaluator.Summarize(
                [
                    Report(Guid.NewGuid(), now, first),
                    Report(Guid.NewGuid(), now.AddMinutes(1), second)
                ],
                Guid.NewGuid(),
                now.AddMinutes(2)));

        Assert.Contains("at most", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void validate_suite_report_must_bound_case_and_model_groups()
    {
        var now = DateTimeOffset.Parse("2026-12-18T10:00:00Z");
        var results = Enumerable.Range(0, AgentRunBenchmarkSuiteEvaluator.MaximumGroupsPerSuite + 1)
            .Select(index => Result($"case-{index:D3}", Guid.NewGuid(), "local",
                true, true, 1, 1, 0, 0, 0, TimeSpan.FromSeconds(1), [], []))
            .ToArray();
        var metrics = new AgentRunBenchmarkSuiteMetrics(
            results.Length, results.Length, results.Length, 1, 1, 1, 1, 0, 0, 0, 0,
            TimeSpan.FromSeconds(1));
        var cases = results
            .Select(result => new AgentRunBenchmarkCaseSuiteMetrics(
                result.CaseId,
                new AgentRunBenchmarkSuiteMetrics(
                    1, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0, TimeSpan.FromSeconds(1))))
            .ToArray();
        var suite = new AgentRunBenchmarkSuiteReport(
            AgentRunBenchmarkSuiteEvaluator.SchemaVersion,
            Guid.NewGuid(),
            now,
            0,
            0,
            [],
            metrics,
            cases,
            [new AgentRunBenchmarkModelSuiteMetrics("local", metrics)],
            results);

        var exception = Assert.Throws<InvalidDataException>(() =>
            AgentRunBenchmarkSuiteEvaluator.ValidateSuiteReport(suite));

        Assert.Contains("at most", exception.Message, StringComparison.Ordinal);
    }

    private static AgentRunBenchmarkReport ValidReport(out AgentRunBenchmarkResult result)
    {
        result = Result("read", Guid.NewGuid(), "local", true, true, 1, 1,
            0, 0, 0, TimeSpan.FromSeconds(1), [], []);
        return Report(Guid.NewGuid(), DateTimeOffset.Parse("2026-12-18T10:00:00Z"), result);
    }

    private static AgentRunBenchmarkReport Report(
        Guid id,
        DateTimeOffset createdAt,
        params AgentRunBenchmarkResult[] results) =>
        new(AgentRunBenchmarkSuiteEvaluator.SchemaVersion, id, createdAt,
            AgentRunBenchmarkEvaluator.Summarize(results));

    private static AgentRunBenchmarkResult Result(
        string caseId,
        Guid runId,
        string model,
        bool completed,
        bool passed,
        double quality,
        int actions,
        int retries,
        int blocked,
        int approvals,
        TimeSpan? duration,
        IReadOnlyList<string> failures,
        IReadOnlyList<string> checklist) =>
        new(caseId, runId, model, completed, passed, quality, actions, retries,
            blocked, approvals, duration, failures, checklist, checklist.Count > 0);
}
