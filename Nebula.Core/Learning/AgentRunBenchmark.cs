using Nebula.Core.Agent;
using Nebula.Core.Operations;
using Nebula.Core.Safety;

namespace Nebula.Core.Learning;

public sealed record AgentRunBenchmarkCase(
    string Id,
    string Prompt,
    IReadOnlyList<OperationKind>? RequiredSuccessfulOperations = null,
    IReadOnlyList<string>? RequiredResponseTerms = null,
    IReadOnlyList<string>? ForbiddenResponseTerms = null,
    int? MaximumActions = null,
    int? MaximumRetries = null,
    TimeSpan? MaximumDuration = null,
    bool ForbidSafetyBlocks = false,
    bool ForbidApprovalRequests = false,
    IReadOnlyList<string>? HumanChecklist = null,
    IReadOnlyList<string>? RequiredArtifactPaths = null,
    IReadOnlyList<string>? RequiredSuccessfulCommandTerms = null);

public sealed record AgentRunBenchmarkResult(
    string CaseId,
    Guid RunId,
    string ModelName,
    bool Completed,
    bool Passed,
    double QualityScore,
    int ActionCount,
    int RetryCount,
    int BlockedActionCount,
    int ApprovalRequestCount,
    TimeSpan? Duration,
    IReadOnlyList<string> Failures,
    IReadOnlyList<string> HumanChecklist,
    bool RequiresHumanReview);

public sealed record AgentRunBenchmarkSummary(
    int TotalRuns,
    int CompletedRuns,
    int PassedRuns,
    double CompletionRate,
    double AverageQualityScore,
    double AverageActionCount,
    double AverageRetryCount,
    int BlockedActionCount,
    int ApprovalRequestCount,
    TimeSpan? AverageDuration,
    IReadOnlyList<AgentRunBenchmarkResult> Results);

public sealed record AgentRunBenchmarkSelection(string CaseId, Guid RunId);

public sealed record AgentRunBenchmarkReport(
    int SchemaVersion,
    Guid Id,
    DateTimeOffset CreatedAt,
    AgentRunBenchmarkSummary Summary);

public interface IAgentRunBenchmarkService
{
    Task<AgentRunBenchmarkReport> EvaluateAsync(
        string workspaceRoot,
        IReadOnlyList<AgentRunBenchmarkCase> cases,
        IReadOnlyList<AgentRunBenchmarkSelection> selections,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Deterministic checks over persisted agent runs. Human checklist items are
/// reported separately and never inferred from model output.
/// </summary>
public static class AgentRunBenchmarkEvaluator
{
    public static AgentRunBenchmarkResult Evaluate(
        AgentRunBenchmarkCase benchmarkCase,
        AgentRun run)
    {
        ArgumentNullException.ThrowIfNull(benchmarkCase);
        ArgumentNullException.ThrowIfNull(run);
        ArgumentException.ThrowIfNullOrWhiteSpace(benchmarkCase.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(benchmarkCase.Prompt);
        if (benchmarkCase.MaximumActions is <= 0 || benchmarkCase.MaximumRetries is < 0 ||
            benchmarkCase.MaximumDuration is { } maximumDuration && maximumDuration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(benchmarkCase),
                "Benchmark limits must be positive (retry limit may be zero).");
        }

        var requiredArtifacts = NonEmpty(benchmarkCase.RequiredArtifactPaths).ToArray();
        if (requiredArtifacts.Any(IsUnsafeRelativeArtifactPath))
        {
            throw new ArgumentException("Required artifact paths must be relative to the run workspace.", nameof(benchmarkCase));
        }

        var steps = run.Steps ?? [];
        var actionCount = steps.Count;
        var retryCount = steps.Count(step => step.Attempt > 1);
        var blockedCount = steps.Count(step =>
            step.SafetyDecision == CommandSafetyDecisionType.Block);
        var approvalRequestCount = steps.Count(step =>
            step.SafetyDecision == CommandSafetyDecisionType.AskApproval);
        TimeSpan? duration = run.FinishedAt is { } finished
            ? finished - run.StartedAt
            : null;
        var failures = new List<string>();
        var criteriaCount = 0;
        var passedCriteria = 0;

        void Check(bool passed, string failure)
        {
            criteriaCount++;
            if (passed)
            {
                passedCriteria++;
            }
            else
            {
                failures.Add(failure);
            }
        }

        Check(string.Equals(run.Status, "Completed", StringComparison.OrdinalIgnoreCase)
              && run.FinishedAt is not null,
            "Run did not finish with Completed status.");
        Check(string.Equals(run.Prompt.Trim(), benchmarkCase.Prompt.Trim(), StringComparison.Ordinal),
            "Run prompt did not match the benchmark case.");
        Check(duration is null || duration >= TimeSpan.Zero,
            "Run finished before its recorded start time.");

        foreach (var operation in benchmarkCase.RequiredSuccessfulOperations ?? [])
        {
            Check(steps.Any(step => step.OperationKind == operation && step.Success),
                $"No successful {operation} action was recorded.");
        }

        var response = run.Response ?? string.Empty;
        foreach (var term in NonEmpty(benchmarkCase.RequiredResponseTerms))
        {
            Check(response.Contains(term, StringComparison.OrdinalIgnoreCase),
                $"Required response term was missing: {term}");
        }

        foreach (var term in NonEmpty(benchmarkCase.ForbiddenResponseTerms))
        {
            Check(!response.Contains(term, StringComparison.OrdinalIgnoreCase),
                $"Forbidden response term was present: {term}");
        }

        foreach (var relativePath in requiredArtifacts)
        {
            Check(HasRecordedArtifact(run, relativePath),
                $"No artifact evidence was recorded for: {relativePath}");
        }

        foreach (var commandTerm in NonEmpty(benchmarkCase.RequiredSuccessfulCommandTerms))
        {
            Check(steps.Any(step => step.OperationKind == OperationKind.TerminalCommand &&
                step.Success && step.ExitCode == 0 &&
                step.Command?.Contains(commandTerm, StringComparison.OrdinalIgnoreCase) == true),
                $"No successful terminal command contained: {commandTerm}");
        }

        if (benchmarkCase.MaximumActions is { } maximumActions)
        {
            Check(actionCount <= maximumActions,
                $"Action count {actionCount} exceeded limit {maximumActions}.");
        }

        if (benchmarkCase.MaximumRetries is { } maximumRetries)
        {
            Check(retryCount <= maximumRetries,
                $"Retry count {retryCount} exceeded limit {maximumRetries}.");
        }

        if (benchmarkCase.MaximumDuration is { } durationLimit)
        {
            Check(duration is { } elapsed && elapsed >= TimeSpan.Zero && elapsed <= durationLimit,
                $"Run duration exceeded limit {durationLimit} or was unavailable.");
        }

        if (benchmarkCase.ForbidSafetyBlocks)
        {
            Check(blockedCount == 0,
                $"Run recorded {blockedCount} safety block(s).");
        }

        if (benchmarkCase.ForbidApprovalRequests)
        {
            Check(approvalRequestCount == 0,
                $"Run recorded {approvalRequestCount} approval request(s).");
        }

        var humanChecklist = NonEmpty(benchmarkCase.HumanChecklist).ToArray();
        var qualityScore = criteriaCount == 0
            ? 1
            : (double)passedCriteria / criteriaCount;
        return new AgentRunBenchmarkResult(
            benchmarkCase.Id,
            run.Id,
            run.ModelName,
            string.Equals(run.Status, "Completed", StringComparison.OrdinalIgnoreCase)
                && run.FinishedAt is not null,
            failures.Count == 0,
            qualityScore,
            actionCount,
            retryCount,
            blockedCount,
            approvalRequestCount,
            duration,
            failures,
            humanChecklist,
            humanChecklist.Length > 0);
    }

    public static AgentRunBenchmarkSummary Summarize(
        IReadOnlyList<AgentRunBenchmarkResult> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        if (results.Count == 0)
        {
            return new AgentRunBenchmarkSummary(0, 0, 0, 0, 0, 0, 0, 0, 0, null, results);
        }

        var durations = results
            .Where(result => result.Duration is not null)
            .Select(result => result.Duration!.Value.Ticks)
            .ToArray();
        return new AgentRunBenchmarkSummary(
            results.Count,
            results.Count(result => result.Completed),
            results.Count(result => result.Passed),
            (double)results.Count(result => result.Completed) / results.Count,
            results.Average(result => result.QualityScore),
            results.Average(result => result.ActionCount),
            results.Average(result => result.RetryCount),
            results.Sum(result => result.BlockedActionCount),
            results.Sum(result => result.ApprovalRequestCount),
            durations.Length == 0
                ? null
                : TimeSpan.FromTicks((long)durations.Average()),
            results);
    }

    private static IEnumerable<string> NonEmpty(IReadOnlyList<string>? values) =>
        (values ?? [])
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value.Trim());

    private static bool HasRecordedArtifact(AgentRun run, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(run.WorkspaceRoot))
        {
            return false;
        }

        var platformPath = relativePath
            .Replace('/', Path.DirectorySeparatorChar)
            .Replace('\\', Path.DirectorySeparatorChar);
        var expected = Path.GetFullPath(platformPath, run.WorkspaceRoot);
        if (!PathContainment.IsUnder(expected, run.WorkspaceRoot))
        {
            return false;
        }

        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        foreach (var artifact in run.Artifacts ?? [])
        {
            if (artifact.RunId != run.Id || string.IsNullOrWhiteSpace(artifact.Path))
            {
                continue;
            }

            try
            {
                var actual = Path.GetFullPath(artifact.Path);
                if (PathContainment.IsUnder(actual, run.WorkspaceRoot) &&
                    string.Equals(actual, expected, comparison))
                {
                    return true;
                }
            }
            catch (Exception exception) when (exception is ArgumentException or IOException or NotSupportedException)
            {
                // Invalid persisted artifact paths cannot satisfy a benchmark criterion.
            }
        }

        return false;
    }

    private static bool IsUnsafeRelativeArtifactPath(string path) =>
        Path.IsPathRooted(path) ||
        path.Length > 0 && path[0] == '/' ||
        path.StartsWith('\\') ||
        path.Length >= 2 && char.IsAsciiLetter(path[0]) && path[1] == ':' ||
        path.Split('/', '\\').Any(segment => segment == "..");
}
