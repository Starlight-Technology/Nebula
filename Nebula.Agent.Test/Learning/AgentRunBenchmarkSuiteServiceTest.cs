using System.Text.Json;

using Nebula.Agent.Application;
using Nebula.Core.Learning;

namespace Nebula.Agent.Test.Learning;

public sealed class AgentRunBenchmarkSuiteServiceTest
{
    [Fact]
    public async Task summarize_async_must_load_persisted_reports_and_write_atomic_suite_report()
    {
        var root = CreateWorkspace();
        try
        {
            var started = DateTimeOffset.Parse("2026-12-18T10:00:00Z");
            var olderId = Guid.Parse("00000000-0000-0000-0000-000000000011");
            var newerId = Guid.Parse("00000000-0000-0000-0000-000000000022");
            var runA = Guid.Parse("00000000-0000-0000-0000-000000000001");
            var runB = Guid.Parse("00000000-0000-0000-0000-000000000002");
            var older = Report(
                olderId,
                started,
                Result("read-marker-v1", runA, "local", true, true, 0.5, 3, 0,
                    0, 0, TimeSpan.FromMinutes(2), [], []));
            var newer = Report(
                newerId,
                started.AddMinutes(1),
                Result("read-marker-v1", runA, "local", true, true, 1, 1, 0,
                    0, 0, TimeSpan.FromSeconds(1), [], []),
                Result("build-run-fixture-v1", runB, "local", false, false, 0,
                    2, 1, 1, 1, null, ["failed"], []));
            var reportDirectory = Path.Combine(root, ".nebula", "benchmarks", "agent-runs");
            await WriteReportAsync(reportDirectory, older);
            await WriteReportAsync(reportDirectory, newer);
            var service = new AgentRunBenchmarkSuiteService(
                new FixedTimeProvider(started.AddHours(1)));

            var suite = await service.SummarizeAsync(root);

            Assert.Equal(started.AddHours(1), suite.CreatedAt);
            Assert.Equal(2, suite.SourceReportCount);
            Assert.Equal(1, suite.DuplicateEvaluationCount);
            Assert.Equal(new[] { olderId, newerId }, suite.SourceReportIds);
            Assert.Equal(2, suite.Metrics.TotalRuns);
            Assert.Equal(1, suite.Metrics.CompletedRuns);
            Assert.Equal(1, suite.Metrics.PassedRuns);
            Assert.Equal(0.5, suite.Metrics.CompletionRate);
            Assert.Equal(0.5, suite.Metrics.PassRate);
            Assert.Equal(0.5, suite.Metrics.AverageQualityScore);
            var suiteDirectory = Path.Combine(root, ".nebula", "benchmarks", "agent-suites");
            var suiteFile = Assert.Single(Directory.GetFiles(suiteDirectory, "*.json"));
            Assert.Equal($"{suite.Id:N}.json", Path.GetFileName(suiteFile));
            Assert.Empty(Directory.GetFiles(suiteDirectory, "*.tmp"));
            var restored = JsonSerializer.Deserialize<AgentRunBenchmarkSuiteReport>(
                await File.ReadAllTextAsync(suiteFile),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            Assert.NotNull(restored);
            Assert.Equal(suite.Id, restored.Id);
            Assert.Equal(suite.Metrics, restored.Metrics);
            Assert.Equal(suite.Results.Count, restored.Results.Count);
            Assert.Equal(suite.Results[0].RunId, restored.Results[0].RunId);
            Assert.Equal(suite.Results[0].QualityScore, restored.Results[0].QualityScore);
            Assert.Equal(2, Directory.GetFiles(reportDirectory, "*.json").Length);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task summarize_async_must_reject_corrupt_or_tampered_reports_without_writing_suite()
    {
        var root = CreateWorkspace();
        try
        {
            var reportDirectory = Path.Combine(root, ".nebula", "benchmarks", "agent-runs");
            Directory.CreateDirectory(reportDirectory);
            await File.WriteAllTextAsync(Path.Combine(reportDirectory, "corrupt.json"), "{ invalid");
            var suiteDirectory = Path.Combine(root, ".nebula", "benchmarks", "agent-suites");
            var service = new AgentRunBenchmarkSuiteService();

            await Assert.ThrowsAsync<InvalidDataException>(() => service.SummarizeAsync(root));
            Assert.False(Directory.Exists(suiteDirectory));

            File.Delete(Path.Combine(reportDirectory, "corrupt.json"));
            var report = Report(
                Guid.NewGuid(),
                DateTimeOffset.UtcNow,
                Result("read-marker-v1", Guid.NewGuid(), "local", true, true, 1,
                    1, 0, 0, 0, TimeSpan.FromSeconds(1), [], []));
            report = report with
            {
                Summary = report.Summary with { CompletedRuns = 0 }
            };
            await WriteReportAsync(reportDirectory, report);

            await Assert.ThrowsAsync<InvalidDataException>(() => service.SummarizeAsync(root));
            Assert.False(Directory.Exists(suiteDirectory));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task summarize_async_must_build_empty_report_when_no_benchmark_reports_exist()
    {
        var root = CreateWorkspace();
        try
        {
            var now = DateTimeOffset.Parse("2026-12-18T10:00:00Z");
            var service = new AgentRunBenchmarkSuiteService(new FixedTimeProvider(now));

            var suite = await service.SummarizeAsync(root);

            Assert.Equal(now, suite.CreatedAt);
            Assert.Equal(0, suite.SourceReportCount);
            Assert.Equal(0, suite.Metrics.TotalRuns);
            Assert.Empty(suite.Results);
            var suiteDirectory = Path.Combine(root, ".nebula", "benchmarks", "agent-suites");
            Assert.Single(Directory.GetFiles(suiteDirectory, "*.json"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task summarize_async_must_reject_report_file_resolving_outside_workspace()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var root = CreateWorkspace();
        var outside = CreateWorkspace();
        try
        {
            var outsideReport = Report(
                Guid.NewGuid(),
                DateTimeOffset.UtcNow,
                Result("read-marker-v1", Guid.NewGuid(), "local", true, true, 1,
                    1, 0, 0, 0, null, [], []));
            var outsideFile = Path.Combine(outside, "outside.json");
            await File.WriteAllTextAsync(outsideFile, JsonSerializer.Serialize(outsideReport));
            var reportDirectory = Path.Combine(root, ".nebula", "benchmarks", "agent-runs");
            Directory.CreateDirectory(reportDirectory);
            File.CreateSymbolicLink(
                Path.Combine(reportDirectory, "linked.json"), outsideFile);

            var service = new AgentRunBenchmarkSuiteService();

            await Assert.ThrowsAsync<InvalidOperationException>(() => service.SummarizeAsync(root));
            Assert.False(Directory.Exists(Path.Combine(root, ".nebula", "benchmarks", "agent-suites")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(outside, recursive: true);
        }
    }

    [Fact]
    public async Task summarize_async_must_bound_the_number_of_persisted_reports()
    {
        var root = CreateWorkspace();
        try
        {
            var reportDirectory = Path.Combine(root, ".nebula", "benchmarks", "agent-runs");
            Directory.CreateDirectory(reportDirectory);
            for (var index = 0; index <= AgentRunBenchmarkSuiteEvaluator.MaximumReports; index++)
            {
                await File.WriteAllTextAsync(
                    Path.Combine(reportDirectory, $"report-{index:D4}.json"), "{}");
            }

            var service = new AgentRunBenchmarkSuiteService();

            await Assert.ThrowsAsync<InvalidDataException>(() => service.SummarizeAsync(root));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task get_latest_async_must_select_latest_suite_and_return_null_when_empty()
    {
        var root = CreateWorkspace();
        try
        {
            var started = DateTimeOffset.Parse("2026-12-18T10:00:00Z");
            var service = new AgentRunBenchmarkSuiteService();
            Assert.Null(await service.GetLatestAsync(root));

            var source = Report(
                Guid.NewGuid(),
                started,
                Result("read-marker-v1", Guid.NewGuid(), "local", true, true, 1,
                    1, 0, 0, 0, TimeSpan.FromSeconds(1), [], []));
            var older = AgentRunBenchmarkSuiteEvaluator.Summarize(
                [source], Guid.Parse("00000000-0000-0000-0000-000000000031"), started);
            var newer = AgentRunBenchmarkSuiteEvaluator.Summarize(
                [source], Guid.Parse("00000000-0000-0000-0000-000000000032"),
                started.AddMinutes(5));
            var suiteDirectory = Path.Combine(root, ".nebula", "benchmarks", "agent-suites");
            Directory.CreateDirectory(suiteDirectory);
            await File.WriteAllTextAsync(
                Path.Combine(suiteDirectory, $"{older.Id:N}.json"),
                JsonSerializer.Serialize(older, new JsonSerializerOptions { WriteIndented = true }));
            await File.WriteAllTextAsync(
                Path.Combine(suiteDirectory, $"{newer.Id:N}.json"),
                JsonSerializer.Serialize(newer, new JsonSerializerOptions { WriteIndented = true }));

            var latest = await service.GetLatestAsync(root);

            Assert.NotNull(latest);
            Assert.Equal(newer.Id, latest.Id);
            Assert.Equal(newer.CreatedAt, latest.CreatedAt);
            Assert.Equal(newer.Metrics, latest.Metrics);
            Assert.Single(latest.Results);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task get_latest_async_must_reject_corrupt_and_tampered_suite_reports()
    {
        var root = CreateWorkspace();
        var outside = CreateWorkspace();
        try
        {
            var suiteDirectory = Path.Combine(root, ".nebula", "benchmarks", "agent-suites");
            Directory.CreateDirectory(suiteDirectory);
            await File.WriteAllTextAsync(Path.Combine(suiteDirectory, "corrupt.json"), "{ invalid");
            var service = new AgentRunBenchmarkSuiteService();

            await Assert.ThrowsAsync<InvalidDataException>(() => service.GetLatestAsync(root));

            File.Delete(Path.Combine(suiteDirectory, "corrupt.json"));
            var started = DateTimeOffset.Parse("2026-12-18T10:00:00Z");
            var source = Report(
                Guid.NewGuid(),
                started,
                Result("read-marker-v1", Guid.NewGuid(), "local", true, true, 1,
                    1, 0, 0, 0, TimeSpan.FromSeconds(1), [], []));
            var suite = AgentRunBenchmarkSuiteEvaluator.Summarize(
                [source], Guid.NewGuid(), started);
            var tampered = suite with
            {
                Metrics = suite.Metrics with { PassedRuns = suite.Metrics.PassedRuns + 1 }
            };
            await File.WriteAllTextAsync(
                Path.Combine(suiteDirectory, $"{tampered.Id:N}.json"),
                JsonSerializer.Serialize(tampered));
            await Assert.ThrowsAsync<InvalidDataException>(() => service.GetLatestAsync(root));

            File.Delete(Path.Combine(suiteDirectory, $"{tampered.Id:N}.json"));
            var outsideFile = Path.Combine(outside, "outside.json");
            await File.WriteAllTextAsync(outsideFile, JsonSerializer.Serialize(suite));
            File.CreateSymbolicLink(
                Path.Combine(suiteDirectory, "linked.json"), outsideFile);
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.GetLatestAsync(root));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(outside, recursive: true);
        }
    }

    [Fact]
    public async Task list_recent_async_must_order_newest_first_bound_results_and_validate_count()
    {
        var root = CreateWorkspace();
        try
        {
            var started = DateTimeOffset.Parse("2026-12-18T10:00:00Z");
            var service = new AgentRunBenchmarkSuiteService();
            Assert.Empty(await service.ListRecentAsync(root));

            var source = Report(
                Guid.NewGuid(),
                started,
                Result("read-marker-v1", Guid.NewGuid(), "local", true, true, 1,
                    1, 0, 0, 0, TimeSpan.FromSeconds(1), [], []));
            var older = AgentRunBenchmarkSuiteEvaluator.Summarize(
                [source], Guid.Parse("00000000-0000-0000-0000-000000000041"),
                started.AddMinutes(1));
            var tiedOlder = AgentRunBenchmarkSuiteEvaluator.Summarize(
                [source], Guid.Parse("00000000-0000-0000-0000-000000000042"),
                started.AddMinutes(3));
            var tiedNewer = AgentRunBenchmarkSuiteEvaluator.Summarize(
                [source], Guid.Parse("00000000-0000-0000-0000-000000000043"),
                started.AddMinutes(3));
            var suiteDirectory = Path.Combine(root, ".nebula", "benchmarks", "agent-suites");
            Directory.CreateDirectory(suiteDirectory);
            foreach (var suite in new[] { tiedNewer, older, tiedOlder })
            {
                await File.WriteAllTextAsync(
                    Path.Combine(suiteDirectory, $"{suite.Id:N}.json"),
                    JsonSerializer.Serialize(suite));
            }

            var recent = await service.ListRecentAsync(root, 2);

            Assert.Equal(new[] { tiedNewer.Id, tiedOlder.Id }, recent.Select(item => item.Id));
            Assert.All(recent, item => Assert.Equal(1, item.Metrics.PassedRuns));
            Assert.Equal(3, (await service.ListRecentAsync(root)).Count);

            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
                () => service.ListRecentAsync(root, 0));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
                () => service.ListRecentAsync(
                    root, AgentRunBenchmarkSuiteService.MaximumHistoryCount + 1));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task list_recent_async_must_include_case_and_model_metrics()
    {
        var root = CreateWorkspace();
        try
        {
            var started = DateTimeOffset.Parse("2026-12-18T10:00:00Z");
            var source = Report(
                Guid.NewGuid(),
                started,
                Result("read-marker-v1", Guid.NewGuid(), "model-a", true, true, 1,
                    1, 0, 0, 0, TimeSpan.FromSeconds(2), [], []),
                Result("write-read-marker-v1", Guid.NewGuid(), "model-b", true, false,
                    0.5, 2, 0, 0, 0, TimeSpan.FromSeconds(4), ["failed"], []));
            var suite = AgentRunBenchmarkSuiteEvaluator.Summarize(
                [source], Guid.NewGuid(), started.AddMinutes(1));
            var suiteDirectory = Path.Combine(root, ".nebula", "benchmarks", "agent-suites");
            Directory.CreateDirectory(suiteDirectory);
            await File.WriteAllTextAsync(
                Path.Combine(suiteDirectory, $"{suite.Id:N}.json"),
                JsonSerializer.Serialize(suite));
            var service = new AgentRunBenchmarkSuiteService();

            var entry = Assert.Single(await service.ListRecentAsync(root));

            Assert.Equal(suite.Id, entry.Id);
            Assert.Equal(
                suite.Cases.Select(item => (item.CaseId, item.Metrics)),
                entry.Cases.Select(item => (item.CaseId, item.Metrics)));
            Assert.Equal(
                suite.Models.Select(item => (item.ModelName, item.Metrics)),
                entry.Models.Select(item => (item.ModelName, item.Metrics)));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string CreateWorkspace()
    {
        var path = Path.Combine(Path.GetTempPath(), $"nebula-benchmark-suite-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static async Task WriteReportAsync(
        string reportDirectory,
        AgentRunBenchmarkReport report)
    {
        Directory.CreateDirectory(reportDirectory);
        await File.WriteAllTextAsync(
            Path.Combine(reportDirectory, $"{report.Id:N}.json"),
            JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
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

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
