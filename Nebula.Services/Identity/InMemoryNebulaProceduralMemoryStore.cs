using Nebula.Core.Identity;

namespace Nebula.Services.Identity;

public sealed class InMemoryNebulaProceduralMemoryStore : INebulaProceduralMemoryStore
{
    private readonly object gate = new();
    private readonly Dictionary<Guid, NebulaProceduralMemory> procedures = [];

    public Task<NebulaProceduralMemory?> GetAsync(
        string userId,
        Guid procedureId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            procedures.TryGetValue(procedureId, out var procedure);
            return Task.FromResult(procedure?.UserId == userId ? procedure : null);
        }
    }

    public Task<IReadOnlyList<NebulaProceduralMemory>> GetRecentAsync(
        string userId,
        string? workspace = null,
        NebulaProceduralMemoryStatus? status = null,
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            IReadOnlyList<NebulaProceduralMemory> result = procedures.Values
                .Where(item => item.UserId == userId
                    && (workspace is null || item.Workspace == workspace)
                    && (status is null || item.Status == status))
                .OrderByDescending(item => item.CreatedAt)
                .Take(Math.Clamp(limit, 1, 500))
                .ToList();
            return Task.FromResult(result);
        }
    }

    public Task<IReadOnlyList<NebulaProceduralMemory>> GetBySourceEpisodeAsync(
        string userId,
        Guid episodeId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            IReadOnlyList<NebulaProceduralMemory> result = procedures.Values
                .Where(item => item.UserId == userId && item.SourceEpisodeIds.Contains(episodeId))
                .OrderByDescending(item => item.CreatedAt)
                .ToList();
            return Task.FromResult(result);
        }
    }

    public Task<NebulaProceduralMemory> SaveProposalIfAbsentAsync(
        NebulaProceduralMemory procedure,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!procedure.IsValid(out var error) || procedure.Status != NebulaProceduralMemoryStatus.Proposed)
        {
            throw new InvalidOperationException($"Invalid procedural memory proposal: {error}");
        }

        lock (gate)
        {
            var existing = procedures.Values.FirstOrDefault(item => item.UserId == procedure.UserId
                && item.Workspace == procedure.Workspace && item.Key == procedure.Key);
            if (existing is not null)
            {
                return Task.FromResult(existing);
            }

            procedures.Add(procedure.Id, procedure);
            return Task.FromResult(procedure);
        }
    }

    public Task<NebulaProceduralMemory?> SetStatusAsync(
        string userId,
        Guid procedureId,
        NebulaProceduralMemoryStatus status,
        DateTimeOffset? validatedAt = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Enum.IsDefined(status) || status == NebulaProceduralMemoryStatus.Proposed)
        {
            throw new ArgumentOutOfRangeException(nameof(status));
        }

        lock (gate)
        {
            if (!procedures.TryGetValue(procedureId, out var current) || current.UserId != userId)
            {
                return Task.FromResult<NebulaProceduralMemory?>(null);
            }

            if (current.Status == NebulaProceduralMemoryStatus.Rejected
                || (current.Status == NebulaProceduralMemoryStatus.Confirmed
                    && status is not NebulaProceduralMemoryStatus.Confirmed and not NebulaProceduralMemoryStatus.NeedsRevalidation))
            {
                return Task.FromResult<NebulaProceduralMemory?>(current);
            }

            var updated = current with
            {
                Status = status,
                LastValidatedAt = status == NebulaProceduralMemoryStatus.Confirmed
                    ? validatedAt ?? DateTimeOffset.UtcNow
                    : current.LastValidatedAt
            };
            procedures[procedureId] = updated;
            return Task.FromResult<NebulaProceduralMemory?>(updated);
        }
    }

    public Task<int> DeleteAllAsync(string userId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            var ids = procedures.Values.Where(item => item.UserId == userId).Select(item => item.Id).ToList();
            foreach (var id in ids)
            {
                procedures.Remove(id);
            }

            return Task.FromResult(ids.Count);
        }
    }

    public Task<bool> DeleteAsync(string userId, Guid procedureId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            if (!procedures.TryGetValue(procedureId, out var procedure) || procedure.UserId != userId)
            {
                return Task.FromResult(false);
            }

            return Task.FromResult(procedures.Remove(procedureId));
        }
    }

    public Task<int> DeleteBySourceEpisodeAsync(string userId, Guid episodeId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            var ids = procedures.Values.Where(item => item.UserId == userId && item.SourceEpisodeIds.Contains(episodeId))
                .Select(item => item.Id).ToList();
            foreach (var id in ids)
            {
                procedures.Remove(id);
            }

            return Task.FromResult(ids.Count);
        }
    }
}
