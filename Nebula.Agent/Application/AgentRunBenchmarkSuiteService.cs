using System.Runtime.CompilerServices;
using System.Text.Json;

using Nebula.Core.Learning;
using Nebula.Core.Safety;

namespace Nebula.Agent.Application;

public sealed class AgentRunBenchmarkSuiteService(TimeProvider? timeProvider = null)
    : IAgentRunBenchmarkSuiteService
{
    public const long MaximumReportBytes = 16 * 1024 * 1024;
    public const int MaximumPersistedSuites = 256;
    public const int DefaultHistoryCount = 10;
    public const int MaximumHistoryCount = 50;

    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true
    };

    private TimeProvider Clock => timeProvider ?? TimeProvider.System;

    public async Task<AgentRunBenchmarkSuiteReport> SummarizeAsync(
        string workspaceRoot,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(workspaceRoot) || !Directory.Exists(workspaceRoot))
        {
            throw new ArgumentException("Workspace root does not exist.", nameof(workspaceRoot));
        }

        var normalizedRoot = Path.GetFullPath(workspaceRoot);
        var reportsDirectory = Path.Combine(
            normalizedRoot, ".nebula", "benchmarks", "agent-runs");
        var reports = new List<AgentRunBenchmarkReport>();
        if (Directory.Exists(reportsDirectory))
        {
            if (!PathContainment.IsUnder(reportsDirectory, normalizedRoot))
            {
                throw new InvalidOperationException(
                    "Benchmark report directory resolves outside the selected workspace.");
            }

            var files = Directory
                .EnumerateFiles(reportsDirectory, "*.json", SearchOption.TopDirectoryOnly)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
            if (files.Length > AgentRunBenchmarkSuiteEvaluator.MaximumReports)
            {
                throw new InvalidDataException(
                    $"At most {AgentRunBenchmarkSuiteEvaluator.MaximumReports} persisted benchmark reports may be aggregated.");
            }

            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!PathContainment.IsUnder(file, normalizedRoot))
                {
                    throw new InvalidOperationException(
                        "A benchmark report resolves outside the selected workspace.");
                }

                var info = new FileInfo(file);
                if (info.Length > MaximumReportBytes)
                {
                    throw new InvalidDataException(
                        $"Benchmark report '{info.Name}' exceeds the {MaximumReportBytes} byte limit.");
                }

                AgentRunBenchmarkReport? report;
                try
                {
                    await using var stream = new FileStream(
                        file, FileMode.Open, FileAccess.Read, FileShare.Read,
                        4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
                    report = await JsonSerializer.DeserializeAsync<AgentRunBenchmarkReport>(
                        stream, ReadOptions, cancellationToken);
                }
                catch (JsonException exception)
                {
                    throw new InvalidDataException(
                        $"Benchmark report '{info.Name}' is not valid JSON: {exception.Message}",
                        exception);
                }

                if (report is null)
                {
                    throw new InvalidDataException(
                        $"Benchmark report '{info.Name}' is empty or invalid.");
                }

                reports.Add(report);
            }
        }

        AgentRunBenchmarkSuiteReport suite;
        try
        {
            suite = AgentRunBenchmarkSuiteEvaluator.Summarize(
                reports, Guid.NewGuid(), Clock.GetUtcNow());
        }
        catch (InvalidDataException exception)
        {
            throw new InvalidDataException(
                $"Persisted benchmark reports are inconsistent: {exception.Message}",
                exception);
        }

        await PersistAsync(normalizedRoot, suite, cancellationToken);
        return suite;
    }

    public async Task<AgentRunBenchmarkSuiteReport?> GetLatestAsync(
        string workspaceRoot,
        CancellationToken cancellationToken = default)
    {
        var normalizedRoot = ValidateWorkspaceRoot(workspaceRoot);
        AgentRunBenchmarkSuiteReport? latest = null;
        await foreach (var report in ReadPersistedSuitesAsync(normalizedRoot, cancellationToken))
        {
            if (latest is null ||
                report.CreatedAt > latest.CreatedAt ||
                report.CreatedAt == latest.CreatedAt && report.Id > latest.Id)
            {
                latest = report;
            }
        }

        return latest;
    }

    public async Task<IReadOnlyList<AgentRunBenchmarkSuiteHistoryEntry>> ListRecentAsync(
        string workspaceRoot,
        int maximumCount = DefaultHistoryCount,
        CancellationToken cancellationToken = default)
    {
        if (maximumCount is < 1 or > MaximumHistoryCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maximumCount),
                $"History count must be between 1 and {MaximumHistoryCount}.");
        }

        var normalizedRoot = ValidateWorkspaceRoot(workspaceRoot);
        var recent = new List<AgentRunBenchmarkSuiteHistoryEntry>();
        await foreach (var report in ReadPersistedSuitesAsync(normalizedRoot, cancellationToken))
        {
            recent.Add(new AgentRunBenchmarkSuiteHistoryEntry(
                report.Id,
                report.CreatedAt,
                report.SourceReportCount,
                report.DuplicateEvaluationCount,
                report.Metrics,
                report.Cases,
                report.Models));
            recent.Sort(CompareHistoryDescending);
            if (recent.Count > maximumCount)
            {
                recent.RemoveAt(recent.Count - 1);
            }
        }

        return recent;
    }

    private static string ValidateWorkspaceRoot(string workspaceRoot)
    {
        if (string.IsNullOrWhiteSpace(workspaceRoot) || !Directory.Exists(workspaceRoot))
        {
            throw new ArgumentException("Workspace root does not exist.", nameof(workspaceRoot));
        }

        return Path.GetFullPath(workspaceRoot);
    }

    private static async IAsyncEnumerable<AgentRunBenchmarkSuiteReport> ReadPersistedSuitesAsync(
        string normalizedRoot,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var suiteDirectory = Path.Combine(
            normalizedRoot, ".nebula", "benchmarks", "agent-suites");
        if (!Directory.Exists(suiteDirectory))
        {
            yield break;
        }

        if (!PathContainment.IsUnder(suiteDirectory, normalizedRoot))
        {
            throw new InvalidOperationException(
                "Benchmark suite directory resolves outside the selected workspace.");
        }

        var files = Directory
            .EnumerateFiles(suiteDirectory, "*.json", SearchOption.TopDirectoryOnly)
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToArray();
        if (files.Length > MaximumPersistedSuites)
        {
            throw new InvalidDataException(
                $"At most {MaximumPersistedSuites} persisted benchmark suite reports may be inspected.");
        }

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!PathContainment.IsUnder(file, normalizedRoot))
            {
                throw new InvalidOperationException(
                    "A benchmark suite report resolves outside the selected workspace.");
            }

            var info = new FileInfo(file);
            if (info.Length > MaximumReportBytes)
            {
                throw new InvalidDataException(
                    $"Benchmark suite report '{info.Name}' exceeds the {MaximumReportBytes} byte limit.");
            }

            AgentRunBenchmarkSuiteReport report;
            try
            {
                await using var stream = new FileStream(
                    file, FileMode.Open, FileAccess.Read, FileShare.Read,
                    4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
                report = await JsonSerializer.DeserializeAsync<AgentRunBenchmarkSuiteReport>(
                    stream, ReadOptions, cancellationToken)
                    ?? throw new InvalidDataException(
                        $"Benchmark suite report '{info.Name}' is empty or invalid.");
            }
            catch (JsonException exception)
            {
                throw new InvalidDataException(
                    $"Benchmark suite report '{info.Name}' is not valid JSON: {exception.Message}",
                    exception);
            }

            try
            {
                AgentRunBenchmarkSuiteEvaluator.ValidateSuiteReport(report);
            }
            catch (InvalidDataException exception)
            {
                throw new InvalidDataException(
                    $"Persisted benchmark suite report '{info.Name}' is inconsistent: {exception.Message}",
                    exception);
            }

            yield return report;
        }
    }

    private static int CompareHistoryDescending(
        AgentRunBenchmarkSuiteHistoryEntry left,
        AgentRunBenchmarkSuiteHistoryEntry right)
    {
        var created = right.CreatedAt.CompareTo(left.CreatedAt);
        return created != 0 ? created : right.Id.CompareTo(left.Id);
    }

    private static async Task PersistAsync(
        string workspaceRoot,
        AgentRunBenchmarkSuiteReport report,
        CancellationToken cancellationToken)
    {
        var directory = Path.Combine(workspaceRoot, ".nebula", "benchmarks", "agent-suites");
        if (!PathContainment.IsUnder(directory, workspaceRoot))
        {
            throw new InvalidOperationException(
                "Benchmark suite directory escapes the selected workspace.");
        }

        Directory.CreateDirectory(directory);
        if (!PathContainment.IsUnder(directory, workspaceRoot))
        {
            throw new InvalidOperationException(
                "Benchmark suite directory resolves outside the selected workspace.");
        }

        var destination = Path.Combine(directory, $"{report.Id:N}.json");
        var temporary = Path.Combine(directory, $".{report.Id:N}.tmp");
        try
        {
            await using (var stream = new FileStream(
                temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(
                    stream, report, WriteOptions, cancellationToken);
                await stream.FlushAsync(cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, destination);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }
}
