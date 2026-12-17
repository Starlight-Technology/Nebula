using System.Text.Json;

using Nebula.Core.Agent;
using Nebula.Core.Interactions;
using Nebula.Core.Learning;
using Nebula.Core.Safety;

namespace Nebula.Agent.Application;

public sealed class AgentRunBenchmarkService(
    IAgentRunStore runStore,
    TimeProvider? timeProvider = null) : IAgentRunBenchmarkService
{
    private const int MaximumCases = 100;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private TimeProvider Clock => timeProvider ?? TimeProvider.System;

    public async Task<AgentRunBenchmarkReport> EvaluateAsync(
        string workspaceRoot,
        IReadOnlyList<AgentRunBenchmarkCase> cases,
        IReadOnlyList<AgentRunBenchmarkSelection> selections,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(cases);
        ArgumentNullException.ThrowIfNull(selections);
        if (string.IsNullOrWhiteSpace(workspaceRoot) || !Directory.Exists(workspaceRoot))
        {
            throw new ArgumentException("Workspace root does not exist.", nameof(workspaceRoot));
        }

        if (cases.Count is 0 or > MaximumCases || selections.Count is 0 or > MaximumCases)
        {
            throw new ArgumentException($"Provide between 1 and {MaximumCases} cases and run selections.");
        }

        var casesById = new Dictionary<string, AgentRunBenchmarkCase>(StringComparer.Ordinal);
        foreach (var benchmarkCase in cases)
        {
            ArgumentNullException.ThrowIfNull(benchmarkCase);
            ArgumentException.ThrowIfNullOrWhiteSpace(benchmarkCase.Id);
            if (!casesById.TryAdd(benchmarkCase.Id, benchmarkCase))
            {
                throw new ArgumentException($"Duplicate benchmark case ID: {benchmarkCase.Id}.", nameof(cases));
            }
        }

        if (selections.Any(selection => selection is null || selection.RunId == Guid.Empty ||
                                        string.IsNullOrWhiteSpace(selection.CaseId) ||
                                        !casesById.ContainsKey(selection.CaseId)))
        {
            throw new ArgumentException("Each selection must reference a known case and a nonempty run ID.", nameof(selections));
        }

        if (selections.Select(selection => selection.RunId).Distinct().Count() != selections.Count)
        {
            throw new ArgumentException("A run may be evaluated only once per report.", nameof(selections));
        }

        var normalizedRoot = Path.GetFullPath(workspaceRoot);
        var results = new List<AgentRunBenchmarkResult>(selections.Count);
        foreach (var selection in selections)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var benchmarkCase = casesById[selection.CaseId];

            var run = await runStore.GetRunAsync(selection.RunId, cancellationToken)
                ?? throw new KeyNotFoundException($"Agent run {selection.RunId} was not found.");
            if (run.Mode != InteractionMode.Agent || string.IsNullOrWhiteSpace(run.WorkspaceRoot) ||
                !SamePath(run.WorkspaceRoot, normalizedRoot))
            {
                throw new InvalidOperationException(
                    $"Agent run {run.Id} is outside the selected Agent workspace.");
            }

            results.Add(AgentRunBenchmarkEvaluator.Evaluate(benchmarkCase, run));
        }

        var report = new AgentRunBenchmarkReport(
            1,
            Guid.NewGuid(),
            Clock.GetUtcNow(),
            AgentRunBenchmarkEvaluator.Summarize(results));
        await PersistAsync(normalizedRoot, report, cancellationToken);
        return report;
    }

    private async Task PersistAsync(
        string workspaceRoot,
        AgentRunBenchmarkReport report,
        CancellationToken cancellationToken)
    {
        var directory = Path.Combine(workspaceRoot, ".nebula", "benchmarks", "agent-runs");
        if (!PathContainment.IsUnder(directory, workspaceRoot))
        {
            throw new InvalidOperationException("Benchmark report directory escapes the selected workspace.");
        }

        Directory.CreateDirectory(directory);
        if (!PathContainment.IsUnder(directory, workspaceRoot))
        {
            throw new InvalidOperationException("Benchmark report directory resolves outside the selected workspace.");
        }

        var destination = Path.Combine(directory, $"{report.Id:N}.json");
        var temporary = Path.Combine(directory, $".{report.Id:N}.tmp");
        try
        {
            await using (var stream = new FileStream(
                temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(stream, report, JsonOptions, cancellationToken);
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

    private static bool SamePath(string first, string second)
    {
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        return string.Equals(
            Path.TrimEndingDirectorySeparator(PathContainment.GetRealPath(first)),
            Path.TrimEndingDirectorySeparator(PathContainment.GetRealPath(second)),
            comparison);
    }
}
