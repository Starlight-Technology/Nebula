namespace Nebula.Core.Learning;

public sealed record NebulaExperimentLabRequest(
    string Name,
    string Hypothesis,
    string Language,
    string Code,
    int TimeoutSeconds = 30,
    long MaxDiskMb = 64,
    string? Workspace = null,
    string? Variables = null,
    string? Environment = null);

public sealed record NebulaExperimentLabResult(
    bool Success,
    string Summary,
    KnowledgeExperiment Experiment,
    string ArtifactDirectory,
    IReadOnlyList<string> Evidence);

public interface INebulaExperimentLabService
{
    Task<NebulaExperimentLabResult> RunAsync(
        string userId,
        NebulaExperimentLabRequest request,
        CancellationToken cancellationToken = default);
}
