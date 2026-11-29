using Nebula.Core.Identity;

namespace Nebula.Agent.Application;

/// <summary>Coordinates operator corrections and forgetting across episodes and their derived memories.</summary>
public sealed class NebulaAutobiographicalMemoryService(
    INebulaEpisodeStore episodes,
    INebulaSemanticMemoryStore semanticMemories,
    INebulaProceduralMemoryStore proceduralMemories,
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

        await InvalidateDerivedMemoriesAsync(userId, episodeId, cancellationToken);
        await semanticMemoryService.ProposeFromEpisodeAsync(userId, episodeId, cancellationToken);
        await proceduralMemoryService.ProposeFromEpisodeAsync(userId, episodeId, cancellationToken);
        return saved;
    }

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

    private async Task InvalidateDerivedMemoriesAsync(
        string userId,
        Guid episodeId,
        CancellationToken cancellationToken)
    {
        await semanticMemories.DeleteBySourceEpisodeAsync(userId, episodeId, cancellationToken);
        await proceduralMemories.DeleteBySourceEpisodeAsync(userId, episodeId, cancellationToken);
    }
}
