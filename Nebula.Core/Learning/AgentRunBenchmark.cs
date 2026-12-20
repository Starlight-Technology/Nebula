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

    Task<AgentRunBenchmarkReport> EvaluateAndPersistAsync(
        string sourceWorkspaceRoot,
        string reportWorkspaceRoot,
        IReadOnlyList<AgentRunBenchmarkCase> cases,
        IReadOnlyList<AgentRunBenchmarkSelection> selections,
        CancellationToken cancellationToken = default);
}

public sealed record AgentRunBenchmarkExecutionOptions(
    string ModelName,
    int MaxSteps = AgentRunBenchmarkExecutionOptions.DefaultMaxSteps,
    int MaxRetriesPerStep = AgentRunBenchmarkExecutionOptions.DefaultMaxRetriesPerStep,
    TimeSpan? RunTimeout = null,
    TimeSpan? SettleTimeout = null,
    TimeSpan? PollInterval = null)
{
    public const int DefaultMaxSteps = 20;
    public const int DefaultMaxRetriesPerStep = 2;
    public static readonly TimeSpan DefaultRunTimeout = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan DefaultSettleTimeout = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan DefaultPollInterval = TimeSpan.FromMilliseconds(500);
}

public sealed record AgentRunBenchmarkExecutionResult(
    IReadOnlyList<AgentRunBenchmarkReport> Reports,
    AgentRunBenchmarkSuiteReport Suite);

public interface IAgentRunBenchmarkExecutor
{
    Task<AgentRunBenchmarkExecutionResult> ExecuteAsync(
        string reportWorkspaceRoot,
        IReadOnlyList<string> caseIds,
        AgentRunBenchmarkExecutionOptions options,
        CancellationToken cancellationToken = default);
}

public sealed record AgentRunBenchmarkSuiteMetrics(
    int TotalRuns,
    int CompletedRuns,
    int PassedRuns,
    double CompletionRate,
    double PassRate,
    double AverageQualityScore,
    double AverageActionCount,
    double AverageRetryCount,
    int BlockedActionCount,
    int ApprovalRequestCount,
    int RequiresHumanReviewCount,
    TimeSpan? AverageDuration);

public sealed record AgentRunBenchmarkCaseSuiteMetrics(
    string CaseId,
    AgentRunBenchmarkSuiteMetrics Metrics);

public sealed record AgentRunBenchmarkModelSuiteMetrics(
    string ModelName,
    AgentRunBenchmarkSuiteMetrics Metrics);

public sealed record AgentRunBenchmarkSuiteReport(
    int SchemaVersion,
    Guid Id,
    DateTimeOffset CreatedAt,
    int SourceReportCount,
    int DuplicateEvaluationCount,
    IReadOnlyList<Guid> SourceReportIds,
    AgentRunBenchmarkSuiteMetrics Metrics,
    IReadOnlyList<AgentRunBenchmarkCaseSuiteMetrics> Cases,
    IReadOnlyList<AgentRunBenchmarkModelSuiteMetrics> Models,
    IReadOnlyList<AgentRunBenchmarkResult> Results);

public sealed record AgentRunBenchmarkSuiteHistoryEntry(
    Guid Id,
    DateTimeOffset CreatedAt,
    int SourceReportCount,
    int DuplicateEvaluationCount,
    AgentRunBenchmarkSuiteMetrics Metrics,
    IReadOnlyList<AgentRunBenchmarkCaseSuiteMetrics> Cases,
    IReadOnlyList<AgentRunBenchmarkModelSuiteMetrics> Models);

public interface IAgentRunBenchmarkSuiteService
{
    Task<AgentRunBenchmarkSuiteReport> SummarizeAsync(
        string workspaceRoot,
        CancellationToken cancellationToken = default);

    Task<AgentRunBenchmarkSuiteReport?> GetLatestAsync(
        string workspaceRoot,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AgentRunBenchmarkSuiteHistoryEntry>> ListRecentAsync(
        string workspaceRoot,
        int maximumCount = 10,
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

public static class AgentRunBenchmarkSuiteEvaluator
{
    public const int SchemaVersion = 1;
    public const int MaximumReports = 256;
    public const int MaximumResultsPerReport = 100;
    public const int MaximumGroupsPerSuite = 100;

    public static AgentRunBenchmarkSuiteReport Summarize(
        IReadOnlyList<AgentRunBenchmarkReport> reports,
        Guid reportId,
        DateTimeOffset createdAt)
    {
        ArgumentNullException.ThrowIfNull(reports);
        if (reportId == Guid.Empty)
        {
            throw new ArgumentException("A suite report requires a nonempty id.", nameof(reportId));
        }

        if (reports.Count > MaximumReports)
        {
            throw new InvalidDataException(
                $"At most {MaximumReports} persisted benchmark reports may be aggregated.");
        }

        var reportIds = new HashSet<Guid>();
        var orderedReports = new List<AgentRunBenchmarkReport>(reports.Count);
        foreach (var report in reports)
        {
            ValidateReport(report, reportIds);
            orderedReports.Add(report);
        }

        orderedReports.Sort((left, right) =>
        {
            var created = left.CreatedAt.CompareTo(right.CreatedAt);
            return created != 0 ? created : left.Id.CompareTo(right.Id);
        });

        var latestByRun = new Dictionary<Guid, AgentRunBenchmarkResult>();
        var duplicateCount = 0;
        foreach (var report in orderedReports)
        {
            foreach (var result in report.Summary.Results)
            {
                if (!latestByRun.TryAdd(result.RunId, result))
                {
                    duplicateCount++;
                    latestByRun[result.RunId] = result;
                }
            }
        }

        var latestResults = latestByRun.Values
            .OrderBy(result => result.CaseId, StringComparer.Ordinal)
            .ThenBy(result => result.RunId)
            .ToArray();
        var cases = latestResults
            .GroupBy(result => result.CaseId, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new AgentRunBenchmarkCaseSuiteMetrics(
                group.Key,
                Aggregate(group)))
            .ToArray();
        var models = latestResults
            .GroupBy(result => result.ModelName, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new AgentRunBenchmarkModelSuiteMetrics(
                group.Key,
                Aggregate(group)))
            .ToArray();
        if (cases.Length > MaximumGroupsPerSuite || models.Length > MaximumGroupsPerSuite)
        {
            throw new InvalidDataException(
                $"A benchmark suite may contain at most {MaximumGroupsPerSuite} case and model groups.");
        }

        return new AgentRunBenchmarkSuiteReport(
            SchemaVersion,
            reportId,
            createdAt,
            orderedReports.Count,
            duplicateCount,
            orderedReports.Select(report => report.Id).ToArray(),
            Aggregate(latestResults),
            cases,
            models,
            latestResults);
    }

    public static void ValidateSuiteReport(AgentRunBenchmarkSuiteReport? report)
    {
        if (report is null)
        {
            throw new InvalidDataException("Benchmark suite report cannot be null.");
        }

        if (report.SchemaVersion != SchemaVersion)
        {
            throw new InvalidDataException(
                $"Unsupported benchmark suite schema version: {report.SchemaVersion}.");
        }

        if (report.Id == Guid.Empty || report.CreatedAt == default)
        {
            throw new InvalidDataException(
                "Benchmark suite reports require a nonempty id and creation timestamp.");
        }

        if (report.SourceReportCount < 0 || report.SourceReportCount > MaximumReports ||
            report.DuplicateEvaluationCount < 0 ||
            report.SourceReportIds is null ||
            report.SourceReportIds.Count != report.SourceReportCount ||
            report.SourceReportIds.Any(id => id == Guid.Empty) ||
            report.SourceReportIds.Distinct().Count() != report.SourceReportIds.Count)
        {
            throw new InvalidDataException(
                "Benchmark suite source report counters or identifiers are inconsistent.");
        }

        if (report.Metrics is null || report.Results is null ||
            report.Cases is null || report.Models is null)
        {
            throw new InvalidDataException(
                "Benchmark suite reports require metrics, results, cases and models.");
        }

        if (report.Cases.Count > MaximumGroupsPerSuite ||
            report.Models.Count > MaximumGroupsPerSuite)
        {
            throw new InvalidDataException(
                $"A benchmark suite may contain at most {MaximumGroupsPerSuite} case and model groups.");
        }

        var runIds = new HashSet<Guid>();
        foreach (var result in report.Results)
        {
            ValidateResult(result);
            if (!runIds.Add(result.RunId))
            {
                throw new InvalidDataException(
                    $"Benchmark suite repeats run {result.RunId} more than once.");
            }
        }

        if (report.Metrics != Aggregate(report.Results))
        {
            throw new InvalidDataException(
                "Benchmark suite metrics do not match its results.");
        }

        var expectedCases = report.Results
            .GroupBy(result => result.CaseId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, Aggregate, StringComparer.Ordinal);
        if (report.Cases.Count != expectedCases.Count ||
            report.Cases.Any(item => item is null ||
                !expectedCases.TryGetValue(item.CaseId, out var metrics) ||
                item.Metrics != metrics))
        {
            throw new InvalidDataException(
                "Benchmark suite case metrics do not match its results.");
        }

        var expectedModels = report.Results
            .GroupBy(result => result.ModelName, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, Aggregate, StringComparer.Ordinal);
        if (report.Models.Count != expectedModels.Count ||
            report.Models.Any(item => item is null ||
                !expectedModels.TryGetValue(item.ModelName, out var metrics) ||
                item.Metrics != metrics))
        {
            throw new InvalidDataException(
                "Benchmark suite model metrics do not match its results.");
        }
    }

    private static void ValidateReport(
        AgentRunBenchmarkReport? report,
        HashSet<Guid> reportIds)
    {
        if (report is null)
        {
            throw new InvalidDataException("Benchmark reports cannot be null.");
        }

        if (report.SchemaVersion != SchemaVersion)
        {
            throw new InvalidDataException(
                $"Unsupported benchmark report schema version: {report.SchemaVersion}.");
        }

        if (report.Id == Guid.Empty || !reportIds.Add(report.Id))
        {
            throw new InvalidDataException("Benchmark report ids must be unique and nonempty.");
        }

        if (report.CreatedAt == default)
        {
            throw new InvalidDataException("Benchmark reports require a creation timestamp.");
        }

        if (report.Summary is null || report.Summary.Results is null)
        {
            throw new InvalidDataException("Benchmark reports require a summary and results.");
        }

        var results = report.Summary.Results;
        if (results.Count is 0 or > MaximumResultsPerReport)
        {
            throw new InvalidDataException(
                $"Benchmark reports must contain between 1 and {MaximumResultsPerReport} results.");
        }

        var runIds = new HashSet<Guid>();
        foreach (var result in results)
        {
            ValidateResult(result);
            if (!runIds.Add(result.RunId))
            {
                throw new InvalidDataException(
                    $"Benchmark report {report.Id} evaluates run {result.RunId} more than once.");
            }
        }

        var recomputed = AgentRunBenchmarkEvaluator.Summarize(results);
        if (!SameSummary(report.Summary, recomputed))
        {
            throw new InvalidDataException(
                $"Benchmark report {report.Id} has a summary that does not match its results.");
        }
    }

    private static void ValidateResult(AgentRunBenchmarkResult? result)
    {
        if (result is null)
        {
            throw new InvalidDataException("Benchmark results cannot be null.");
        }

        if (string.IsNullOrWhiteSpace(result.CaseId) || result.RunId == Guid.Empty ||
            result.ModelName is null)
        {
            throw new InvalidDataException("Benchmark results require a case, run and model.");
        }

        if (result.ActionCount < 0 || result.RetryCount < 0 ||
            result.BlockedActionCount < 0 || result.ApprovalRequestCount < 0 ||
            result.RetryCount > result.ActionCount ||
            result.BlockedActionCount > result.ActionCount ||
            result.ApprovalRequestCount > result.ActionCount)
        {
            throw new InvalidDataException(
                $"Benchmark result for run {result.RunId} has invalid action counters.");
        }

        if (!double.IsFinite(result.QualityScore) || result.QualityScore is < 0 or > 1)
        {
            throw new InvalidDataException(
                $"Benchmark result for run {result.RunId} has an invalid quality score.");
        }

        if (result.Duration is { } duration && duration < TimeSpan.Zero)
        {
            throw new InvalidDataException(
                $"Benchmark result for run {result.RunId} has a negative duration.");
        }

        if (result.Failures is null || result.Failures.Any(string.IsNullOrWhiteSpace) ||
            result.HumanChecklist is null ||
            result.HumanChecklist.Any(string.IsNullOrWhiteSpace))
        {
            throw new InvalidDataException(
                $"Benchmark result for run {result.RunId} has invalid criteria text.");
        }

        if (result.Passed != (result.Failures.Count == 0) ||
            result.Passed && !result.Completed ||
            result.RequiresHumanReview != (result.HumanChecklist.Count > 0))
        {
            throw new InvalidDataException(
                $"Benchmark result for run {result.RunId} has inconsistent completion or review flags.");
        }
    }

    private static bool SameSummary(
        AgentRunBenchmarkSummary stored,
        AgentRunBenchmarkSummary computed) =>
        stored.TotalRuns == computed.TotalRuns &&
        stored.CompletedRuns == computed.CompletedRuns &&
        stored.PassedRuns == computed.PassedRuns &&
        stored.CompletionRate == computed.CompletionRate &&
        stored.AverageQualityScore == computed.AverageQualityScore &&
        stored.AverageActionCount == computed.AverageActionCount &&
        stored.AverageRetryCount == computed.AverageRetryCount &&
        stored.BlockedActionCount == computed.BlockedActionCount &&
        stored.ApprovalRequestCount == computed.ApprovalRequestCount &&
        stored.AverageDuration == computed.AverageDuration &&
        stored.Results.Count == computed.Results.Count;

    private static AgentRunBenchmarkSuiteMetrics Aggregate(
        IEnumerable<AgentRunBenchmarkResult> source)
    {
        var results = source as IReadOnlyList<AgentRunBenchmarkResult> ?? source.ToArray();
        if (results.Count == 0)
        {
            return new AgentRunBenchmarkSuiteMetrics(
                0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, null);
        }

        var durations = results
            .Where(result => result.Duration is not null)
            .Select(result => result.Duration!.Value.Ticks)
            .ToArray();
        var completed = results.Count(result => result.Completed);
        var passed = results.Count(result => result.Passed);
        return new AgentRunBenchmarkSuiteMetrics(
            results.Count,
            completed,
            passed,
            (double)completed / results.Count,
            (double)passed / results.Count,
            results.Average(result => result.QualityScore),
            results.Average(result => result.ActionCount),
            results.Average(result => result.RetryCount),
            results.Sum(result => result.BlockedActionCount),
            results.Sum(result => result.ApprovalRequestCount),
            results.Count(result => result.RequiresHumanReview),
            durations.Length == 0
                ? null
                : TimeSpan.FromTicks((long)durations.Average()));
    }
}
