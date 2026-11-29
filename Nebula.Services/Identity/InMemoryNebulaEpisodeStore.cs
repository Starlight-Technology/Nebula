using Nebula.Core.Identity;

namespace Nebula.Services.Identity;

public sealed class InMemoryNebulaEpisodeStore : INebulaEpisodeStore
{
    private readonly object gate = new();
    private readonly Dictionary<Guid, NebulaAutobiographicalEpisode> episodes = [];

    public Task<NebulaAutobiographicalEpisode?> GetAsync(
        string userId,
        Guid episodeId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            episodes.TryGetValue(episodeId, out var episode);
            return Task.FromResult(episode is not null
                && episode.UserId == userId
                && (episode.ExpiresAt is null || episode.ExpiresAt > DateTimeOffset.UtcNow)
                    ? episode
                    : null);
        }
    }

    public Task<IReadOnlyList<NebulaAutobiographicalEpisode>> GetRecentAsync(
        string userId,
        Guid? conversationId = null,
        string? workspace = null,
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            IReadOnlyList<NebulaAutobiographicalEpisode> result = episodes.Values
                .Where(episode => episode.UserId == userId
                    && (episode.ExpiresAt is null || episode.ExpiresAt > DateTimeOffset.UtcNow)
                    && (conversationId is null || episode.ConversationId == conversationId)
                    && (workspace is null || string.Equals(episode.Workspace, workspace, StringComparison.Ordinal)))
                .OrderByDescending(episode => episode.OccurredAt)
                .Take(Math.Clamp(limit, 1, 500))
                .ToList();
            return Task.FromResult(result);
        }
    }

    public Task<NebulaAutobiographicalEpisode> SaveIfAbsentAsync(
        NebulaAutobiographicalEpisode episode,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!episode.IsValid(out var error))
        {
            throw new ArgumentException(error, nameof(episode));
        }

        lock (gate)
        {
            if (!episodes.TryGetValue(episode.Id, out var existing))
            {
                episodes.Add(episode.Id, episode);
                existing = episode;
            }
            else if (!string.Equals(existing.UserId, episode.UserId, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Episode id is already assigned to another user.");
            }

            return Task.FromResult(existing);
        }
    }

    public Task<NebulaAutobiographicalEpisode?> UpdateAsync(
        NebulaAutobiographicalEpisode episode,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!episode.IsValid(out var error))
        {
            throw new ArgumentException(error, nameof(episode));
        }

        lock (gate)
        {
            if (!episodes.TryGetValue(episode.Id, out var current) || current.UserId != episode.UserId
                || (current.ExpiresAt is { } expiry && expiry <= DateTimeOffset.UtcNow))
            {
                return Task.FromResult<NebulaAutobiographicalEpisode?>(null);
            }

            episodes[episode.Id] = episode;
            return Task.FromResult<NebulaAutobiographicalEpisode?>(episode);
        }
    }

    public Task<bool> DeleteAsync(string userId, Guid episodeId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            if (!episodes.TryGetValue(episodeId, out var episode) || episode.UserId != userId)
            {
                return Task.FromResult(false);
            }

            return Task.FromResult(episodes.Remove(episodeId));
        }
    }

    public Task<int> DeleteExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            var expired = episodes.Values.Where(episode => episode.ExpiresAt is { } expiresAt && expiresAt <= now)
                .Select(episode => episode.Id)
                .ToList();
            foreach (var id in expired)
            {
                episodes.Remove(id);
            }

            return Task.FromResult(expired.Count);
        }
    }

    public Task<int> DeleteAllAsync(string userId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            var ownedIds = episodes.Values.Where(episode => episode.UserId == userId)
                .Select(episode => episode.Id).ToList();
            foreach (var id in ownedIds)
            {
                episodes.Remove(id);
            }

            return Task.FromResult(ownedIds.Count);
        }
    }
}
