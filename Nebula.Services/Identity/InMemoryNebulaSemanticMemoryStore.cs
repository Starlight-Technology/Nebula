using Nebula.Core.Identity;

namespace Nebula.Services.Identity;

public sealed class InMemoryNebulaSemanticMemoryStore : INebulaSemanticMemoryStore
{
    private readonly object gate = new();
    private readonly Dictionary<Guid, NebulaSemanticMemoryFact> facts = [];

    public Task<NebulaSemanticMemoryFact?> GetAsync(
        string userId,
        Guid factId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            facts.TryGetValue(factId, out var fact);
            return Task.FromResult(fact is not null && fact.UserId == userId ? fact : null);
        }
    }

    public Task<IReadOnlyList<NebulaSemanticMemoryFact>> GetRecentAsync(
        string userId,
        NebulaSemanticMemoryStatus? status = null,
        string? scope = null,
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            IReadOnlyList<NebulaSemanticMemoryFact> result = facts.Values
                .Where(fact => fact.UserId == userId
                    && (status is null || fact.Status == status)
                    && (scope is null || fact.Scope == scope))
                .OrderByDescending(fact => fact.CreatedAt)
                .Take(Math.Clamp(limit, 1, 500))
                .ToList();
            return Task.FromResult(result);
        }
    }

    public Task<IReadOnlyList<NebulaSemanticMemoryFact>> GetBySourceEpisodeAsync(
        string userId,
        Guid episodeId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            IReadOnlyList<NebulaSemanticMemoryFact> result = facts.Values
                .Where(fact => fact.UserId == userId
                    && fact.EffectiveSourceEpisodeIds.Contains(episodeId))
                .OrderByDescending(fact => fact.CreatedAt)
                .ToList();
            return Task.FromResult(result);
        }
    }

    public Task<NebulaSemanticMemoryFact> SaveProposalIfAbsentAsync(
        NebulaSemanticMemoryFact fact,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!fact.IsValid(out var error) || fact.Status != NebulaSemanticMemoryStatus.Proposed)
        {
            throw new ArgumentException(string.IsNullOrWhiteSpace(error)
                ? "New semantic memory must start as a proposal."
                : error, nameof(fact));
        }

        lock (gate)
        {
            var existing = facts.Values.FirstOrDefault(value => value.UserId == fact.UserId
                && value.Scope == fact.Scope && value.Key == fact.Key);
            if (existing is not null)
            {
                return Task.FromResult(existing);
            }

            facts[fact.Id] = fact;
            return Task.FromResult(fact);
        }
    }

    public Task<NebulaSemanticMemoryFact?> SetStatusAsync(
        string userId,
        Guid factId,
        NebulaSemanticMemoryStatus status,
        DateTimeOffset? validatedAt = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Enum.IsDefined(status) || status == NebulaSemanticMemoryStatus.Proposed)
        {
            throw new ArgumentException("A review status is required.", nameof(status));
        }

        lock (gate)
        {
            if (!facts.TryGetValue(factId, out var fact) || fact.UserId != userId)
            {
                return Task.FromResult<NebulaSemanticMemoryFact?>(null);
            }

            if (fact.Status == NebulaSemanticMemoryStatus.Rejected
                || (fact.Status == NebulaSemanticMemoryStatus.Confirmed
                    && status is not NebulaSemanticMemoryStatus.Confirmed and not NebulaSemanticMemoryStatus.NeedsRevalidation))
            {
                return Task.FromResult<NebulaSemanticMemoryFact?>(fact);
            }

            var updated = fact with
            {
                Status = status,
                LastValidatedAt = status == NebulaSemanticMemoryStatus.Confirmed
                    ? validatedAt ?? DateTimeOffset.UtcNow
                    : null
            };
            facts[factId] = updated;
            return Task.FromResult<NebulaSemanticMemoryFact?>(updated);
        }
    }

    public Task<int> DeleteAllAsync(string userId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            var ownedIds = facts.Values.Where(fact => fact.UserId == userId).Select(fact => fact.Id).ToList();
            foreach (var id in ownedIds)
            {
                facts.Remove(id);
            }

            return Task.FromResult(ownedIds.Count);
        }
    }

    public Task<bool> DeleteAsync(string userId, Guid factId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            if (!facts.TryGetValue(factId, out var fact) || fact.UserId != userId)
            {
                return Task.FromResult(false);
            }

            return Task.FromResult(facts.Remove(factId));
        }
    }

    public Task<int> DeleteBySourceEpisodeAsync(string userId, Guid episodeId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            var ids = facts.Values.Where(fact => fact.UserId == userId
                    && fact.EffectiveSourceEpisodeIds.Contains(episodeId))
                .Select(fact => fact.Id).ToList();
            foreach (var id in ids)
            {
                facts.Remove(id);
            }

            return Task.FromResult(ids.Count);
        }
    }
}
