using Nebula.Core.Identity;

namespace Nebula.Agent.Application;

/// <summary>Coordinates operator corrections and forgetting across episodes and their derived memories.</summary>
public sealed class NebulaAutobiographicalMemoryService(
    INebulaEpisodeStore episodes,
    INebulaSemanticMemoryStore semanticMemories,
    INebulaProceduralMemoryStore proceduralMemories,
    INebulaEpisodeCorrectionStore corrections,
    NebulaSemanticMemoryService semanticMemoryService,
    NebulaProceduralMemoryService proceduralMemoryService)
{
    public Task<IReadOnlyList<NebulaAutobiographicalEpisode>> GetTimelineAsync(
        string userId,
        string? workspace = null,
        int limit = 200,
        CancellationToken cancellationToken = default) =>
        episodes.GetRecentAsync(userId, workspace: workspace,
            limit: Math.Clamp(limit, 1, 500), cancellationToken: cancellationToken);

    public async Task<NebulaAutobiographicalEpisode?> CorrectEpisodeAsync(
        string userId,
        Guid episodeId,
        string action,
        string outcome,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(action) || action.Length > 4000
            || string.IsNullOrWhiteSpace(outcome) || outcome.Length > 2000)
        {
            throw new ArgumentException("A corrected action (up to 4000 characters) and outcome (up to 2000 characters) are required.");
        }

        var current = await episodes.GetAsync(userId, episodeId, cancellationToken);
        if (current is null)
        {
            return null;
        }

        var invalidated = await SnapshotDerivedMemoriesAsync(userId, episodeId, cancellationToken);
        var existing = await corrections.GetForEpisodeAsync(userId, episodeId, 500, cancellationToken);
        var version = existing.Count == 0 ? 1 : existing.Max(value => value.Version) + 1;

        var correctedProvenance = $"operator-correction:{current.Provenance}";
        var updated = current with
        {
            Action = action.Trim(),
            Outcome = outcome.Trim(),
            Provenance = correctedProvenance.Length > 256 ? correctedProvenance[..256] : correctedProvenance
        };
        var saved = await episodes.UpdateAsync(updated, cancellationToken);
        if (saved is null)
        {
            return null;
        }

        await corrections.AddAsync(new NebulaEpisodeCorrection(
            Guid.NewGuid(),
            userId,
            episodeId,
            version,
            current.Action,
            current.Outcome,
            current.Provenance,
            saved.Action,
            saved.Outcome,
            saved.Provenance,
            DateTimeOffset.UtcNow,
            "operator",
            invalidated), cancellationToken);

        await InvalidateDerivedMemoriesAsync(userId, episodeId, cancellationToken);
        await semanticMemoryService.ProposeFromEpisodeAsync(userId, episodeId, cancellationToken);
        await proceduralMemoryService.ProposeFromEpisodeAsync(userId, episodeId, cancellationToken);
        return saved;
    }

    public Task<IReadOnlyList<NebulaEpisodeCorrection>> GetEpisodeHistoryAsync(
        string userId,
        Guid episodeId,
        int limit = 50,
        CancellationToken cancellationToken = default) =>
        corrections.GetForEpisodeAsync(userId, episodeId, Math.Clamp(limit, 1, 500), cancellationToken);

    public async Task<bool> ForgetEpisodeAsync(
        string userId,
        Guid episodeId,
        CancellationToken cancellationToken = default)
    {
        if (await episodes.GetAsync(userId, episodeId, cancellationToken) is null)
        {
            return false;
        }

        await InvalidateDerivedMemoriesAsync(userId, episodeId, cancellationToken);
        await corrections.DeleteByEpisodeAsync(userId, episodeId, cancellationToken);
        return await episodes.DeleteAsync(userId, episodeId, cancellationToken);
    }

    public Task<bool> ForgetSemanticMemoryAsync(
        string userId,
        Guid factId,
        CancellationToken cancellationToken = default) =>
        semanticMemories.DeleteAsync(userId, factId, cancellationToken);

    public Task<bool> ForgetProceduralMemoryAsync(
        string userId,
        Guid procedureId,
        CancellationToken cancellationToken = default) =>
        proceduralMemories.DeleteAsync(userId, procedureId, cancellationToken);

    private async Task<IReadOnlyList<NebulaInvalidatedMemory>> SnapshotDerivedMemoriesAsync(
        string userId,
        Guid episodeId,
        CancellationToken cancellationToken)
    {
        var snapshots = new List<NebulaInvalidatedMemory>();
        foreach (var fact in await semanticMemories.GetBySourceEpisodeAsync(userId, episodeId, cancellationToken))
        {
            snapshots.Add(new NebulaInvalidatedMemory("semantic", fact.Id, Bound(fact.Statement)));
        }

        foreach (var procedure in await proceduralMemories.GetBySourceEpisodeAsync(userId, episodeId, cancellationToken))
        {
            var summary = procedure.Steps.Count == 0
                ? procedure.Name
                : $"{procedure.Name}: {string.Join("; ", procedure.Steps)}";
            snapshots.Add(new NebulaInvalidatedMemory("procedural", procedure.Id, Bound(summary)));
        }

        return snapshots;
    }

    private static string Bound(string value) =>
        value.Length <= 1000 ? value : value[..1000];

    private async Task InvalidateDerivedMemoriesAsync(
        string userId,
        Guid episodeId,
        CancellationToken cancellationToken)
    {
        await semanticMemories.DeleteBySourceEpisodeAsync(userId, episodeId, cancellationToken);
        await proceduralMemories.DeleteBySourceEpisodeAsync(userId, episodeId, cancellationToken);
    }
}
