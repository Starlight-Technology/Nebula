namespace Nebula.Core.Learning;

public enum NebulaKnowledgeIssueKind
{
    MissingSource = 0,
    Stale = 1,
    LowConfidence = 2,
    UnsupportedClaim = 3,
    Contradiction = 4
}

public enum NebulaKnowledgeIssueSeverity
{
    Info = 0,
    Warning = 1,
    Critical = 2
}

public sealed record NebulaKnowledgeIssue(
    Guid KnowledgeItemId,
    string Title,
    NebulaKnowledgeIssueKind Kind,
    NebulaKnowledgeIssueSeverity Severity,
    string Message);

public sealed record NebulaKnowledgeEvaluationReport(
    DateTimeOffset GeneratedAt,
    int ItemCount,
    IReadOnlyList<NebulaKnowledgeIssue> Issues)
{
    public bool IsHealthy => Issues.All(issue =>
        issue.Severity != NebulaKnowledgeIssueSeverity.Critical);

    public int CriticalCount => Issues.Count(issue =>
        issue.Severity == NebulaKnowledgeIssueSeverity.Critical);

    public int WarningCount => Issues.Count(issue =>
        issue.Severity == NebulaKnowledgeIssueSeverity.Warning);

    public string BuildSummary()
    {
        if (Issues.Count == 0)
        {
            return $"Conhecimento avaliado: {ItemCount} item(ns), nenhum problema detectado.";
        }

        return $"Conhecimento avaliado: {ItemCount} item(ns), {CriticalCount} critico(s) e {WarningCount} aviso(s).";
    }
}

public interface INebulaKnowledgeEvaluator
{
    Task<NebulaKnowledgeEvaluationReport> EvaluateAsync(
        IReadOnlyList<KnowledgeLookupResult> items,
        CancellationToken cancellationToken = default);

    Task<NebulaKnowledgeEvaluationReport> EvaluateRecentAsync(
        int limit = 100,
        CancellationToken cancellationToken = default);
}
