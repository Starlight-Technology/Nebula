using Nebula.Core.Identity;

namespace Nebula.Services.Identity;

public sealed class InMemoryNebulaEpisodeCorrectionStore : INebulaEpisodeCorrectionStore
{
    private readonly object gate = new();
    private readonly Dictionary<Guid, NebulaEpisodeCorrection> corrections = [];

    public Task<NebulaEpisodeCorrection> AddAsync(
        NebulaEpisodeCorrection correction,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!correction.IsValid(out var error))
        {
            throw new ArgumentException(error, nameof(correction));
        }

        lock (gate)
        {
            corrections[correction.Id] = correction;
            return Task.FromResult(correction);
        }
    }

    public Task<IReadOnlyList<NebulaEpisodeCorrection>> GetForEpisodeAsync(
        string userId,
        Guid episodeId,
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            IReadOnlyList<NebulaEpisodeCorrection> result = corrections.Values
                .Where(value => value.UserId == userId && value.EpisodeId == episodeId)
                .OrderByDescending(value => value.Version)
                .Take(Math.Clamp(limit, 1, 500))
                .ToList();
            return Task.FromResult(result);
        }
    }

    public Task<IReadOnlyList<NebulaEpisodeCorrection>> GetForUserAsync(
        string userId,
        int limit = 500,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            IReadOnlyList<NebulaEpisodeCorrection> result = corrections.Values
                .Where(value => value.UserId == userId)
                .OrderByDescending(value => value.CorrectedAt)
                .Take(Math.Clamp(limit, 1, 5000))
                .ToList();
            return Task.FromResult(result);
        }
    }

    public Task<int> DeleteByEpisodeAsync(
        string userId,
        Guid episodeId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            var ids = corrections.Values
                .Where(value => value.UserId == userId && value.EpisodeId == episodeId)
                .Select(value => value.Id)
                .ToList();
            foreach (var id in ids)
            {
                corrections.Remove(id);
            }

            return Task.FromResult(ids.Count);
        }
    }

    public Task<int> DeleteAllAsync(string userId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            var ids = corrections.Values.Where(value => value.UserId == userId).Select(value => value.Id).ToList();
            foreach (var id in ids)
            {
                corrections.Remove(id);
            }

            return Task.FromResult(ids.Count);
        }
    }
}
