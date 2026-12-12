namespace Nebula.Core.Learning;

public enum NebulaClaimKind
{
    Observation = 0,
    Hypothesis = 1,
    Inference = 2,
    ConfirmedFact = 3
}

public sealed record NebulaEpistemicClaim(
    Guid Id,
    NebulaClaimKind Kind,
    string Statement,
    double Confidence,
    string? SourceUrl,
    string? SourceTitle,
    DateTimeOffset? RetrievedAt,
    string? EvidenceExcerpt,
    string Provenance,
    DateTimeOffset CreatedAt)
{
    public bool IsValid(out string error)
    {
        if (Id == Guid.Empty || !Enum.IsDefined(Kind)
            || string.IsNullOrWhiteSpace(Statement) || Statement.Length > 2000
            || string.IsNullOrWhiteSpace(Provenance) || Provenance.Length > 256
            || double.IsNaN(Confidence) || double.IsInfinity(Confidence)
            || Confidence is < 0 or > 1)
        {
            error = "Epistemic claims require an id, kind, bounded statement, provenance and confidence.";
            return false;
        }

        error = string.Empty;
        return true;
    }
}

public sealed record ExploratoryResearchRequest(
    string Question,
    KnowledgeDomain Domain = KnowledgeDomain.General,
    int MaxCycles = 2,
    int MaxSourcesPerCycle = 5,
    bool PreferRecentSources = false,
    string? Workspace = null,
    Guid? ObjectiveId = null);

public sealed record ExploratoryResearchSource(
    string Title,
    string Url,
    string Publisher,
    DateTimeOffset RetrievedAt,
    double SourceScore,
    bool IsPrimarySource,
    string Excerpt);

public sealed record ExploratoryResearchCycle(
    int Number,
    string Query,
    IReadOnlyList<ExploratoryResearchSource> Sources,
    IReadOnlyList<NebulaEpistemicClaim> Claims,
    string? StopReason);

public sealed record ExploratoryResearchResult(
    bool Success,
    string Summary,
    IReadOnlyList<ExploratoryResearchCycle> Cycles,
    IReadOnlyList<NebulaEpistemicClaim> Claims,
    IReadOnlyList<string> Warnings,
    string StopReason);

public interface IExploratoryResearchService
{
    Task<ExploratoryResearchResult> ExploreAsync(
        ExploratoryResearchRequest request,
        CancellationToken cancellationToken = default);
}
