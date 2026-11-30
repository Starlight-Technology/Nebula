using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Nebula.Core.Identity;
using Nebula.Postgres.Context.Entities;

namespace Nebula.Postgres.Context;

public sealed class PostgresNebulaSemanticMemoryStore(PostgresContext context) : INebulaSemanticMemoryStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<NebulaSemanticMemoryFact?> GetAsync(
        string userId,
        Guid factId,
        CancellationToken cancellationToken = default)
    {
        var entity = await context.NebulaSemanticMemories.AsNoTracking()
            .SingleOrDefaultAsync(value => value.UserId == userId && value.Id == factId, cancellationToken);
        return entity is null ? null : Map(entity);
    }

    public async Task<IReadOnlyList<NebulaSemanticMemoryFact>> GetRecentAsync(
        string userId,
        NebulaSemanticMemoryStatus? status = null,
        string? scope = null,
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        var query = context.NebulaSemanticMemories.AsNoTracking().Where(value => value.UserId == userId);
        if (status is { } selectedStatus)
        {
            query = query.Where(value => value.Status == (int)selectedStatus);
        }

        if (scope is not null)
        {
            query = query.Where(value => value.Scope == scope);
        }

        var entities = await query.OrderByDescending(value => value.CreatedAt)
            .Take(Math.Clamp(limit, 1, 500))
            .ToListAsync(cancellationToken);
        return entities.Select(Map).ToList();
    }

    public async Task<IReadOnlyList<NebulaSemanticMemoryFact>> GetBySourceEpisodeAsync(
        string userId,
        Guid episodeId,
        CancellationToken cancellationToken = default)
    {
        var token = episodeId.ToString();
        var entities = await context.NebulaSemanticMemories.AsNoTracking()
            .Where(value => value.UserId == userId
                && (value.SourceEpisodeId == episodeId || value.SourceEpisodeIdsJson.Contains(token)))
            .OrderByDescending(value => value.CreatedAt)
            .ToListAsync(cancellationToken);
        return entities.Select(Map).ToList();
    }

    public async Task<NebulaSemanticMemoryFact> SaveProposalIfAbsentAsync(
        NebulaSemanticMemoryFact fact,
        CancellationToken cancellationToken = default)
    {
        if (!fact.IsValid(out var error) || fact.Status != NebulaSemanticMemoryStatus.Proposed)
        {
            throw new ArgumentException(string.IsNullOrWhiteSpace(error)
                ? "New semantic memory must start as a proposal."
                : error, nameof(fact));
        }

        var existing = await context.NebulaSemanticMemories.AsNoTracking()
            .SingleOrDefaultAsync(value => value.UserId == fact.UserId
                && value.Scope == fact.Scope && value.Key == fact.Key, cancellationToken);
        if (existing is not null)
        {
            return Map(existing);
        }

        var entity = Map(fact);
        context.NebulaSemanticMemories.Add(entity);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return Map(entity);
        }
        catch (DbUpdateException)
        {
            context.Entry(entity).State = EntityState.Detached;
            existing = await context.NebulaSemanticMemories.AsNoTracking()
                .SingleOrDefaultAsync(value => value.UserId == fact.UserId
                    && value.Scope == fact.Scope && value.Key == fact.Key, cancellationToken);
            if (existing is not null)
            {
                return Map(existing);
            }

            throw;
        }
    }

    public async Task<NebulaSemanticMemoryFact?> SetStatusAsync(
        string userId,
        Guid factId,
        NebulaSemanticMemoryStatus status,
        DateTimeOffset? validatedAt = null,
        CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(status) || status == NebulaSemanticMemoryStatus.Proposed)
        {
            throw new ArgumentException("A review status is required.", nameof(status));
        }

        var entity = await context.NebulaSemanticMemories
            .SingleOrDefaultAsync(value => value.UserId == userId && value.Id == factId, cancellationToken);
        if (entity is null)
        {
            return null;
        }

        var current = (NebulaSemanticMemoryStatus)entity.Status;
        if (current == NebulaSemanticMemoryStatus.Rejected
            || (current == NebulaSemanticMemoryStatus.Confirmed
                && status is not NebulaSemanticMemoryStatus.Confirmed and not NebulaSemanticMemoryStatus.NeedsRevalidation))
        {
            return Map(entity);
        }

        entity.Status = (int)status;
        entity.LastValidatedAt = status == NebulaSemanticMemoryStatus.Confirmed
            ? validatedAt ?? DateTimeOffset.UtcNow
            : null;
        await context.SaveChangesAsync(cancellationToken);
        return Map(entity);
    }

    public Task<int> DeleteAllAsync(string userId, CancellationToken cancellationToken = default) =>
        context.NebulaSemanticMemories.Where(value => value.UserId == userId).ExecuteDeleteAsync(cancellationToken);

    public async Task<bool> DeleteAsync(string userId, Guid factId, CancellationToken cancellationToken = default) =>
        await context.NebulaSemanticMemories.Where(value => value.UserId == userId && value.Id == factId)
            .ExecuteDeleteAsync(cancellationToken) > 0;

    public Task<int> DeleteBySourceEpisodeAsync(string userId, Guid episodeId, CancellationToken cancellationToken = default)
    {
        var token = episodeId.ToString();
        return context.NebulaSemanticMemories
            .Where(value => value.UserId == userId
                && (value.SourceEpisodeId == episodeId || value.SourceEpisodeIdsJson.Contains(token)))
            .ExecuteDeleteAsync(cancellationToken);
    }

    private static NebulaSemanticMemoryEntity Map(NebulaSemanticMemoryFact fact) => new()
    {
        Id = fact.Id,
        UserId = fact.UserId,
        Scope = fact.Scope,
        Key = fact.Key,
        Statement = fact.Statement,
        SourceEpisodeId = fact.SourceEpisodeId,
        Provenance = fact.Provenance,
        Confidence = fact.Confidence,
        Status = (int)fact.Status,
        Kind = (int)fact.Kind,
        Sensitivity = (int)fact.Sensitivity,
        SourceEpisodeIdsJson = JsonSerializer.Serialize(fact.EffectiveSourceEpisodeIds, JsonOptions),
        CreatedAt = fact.CreatedAt,
        LastValidatedAt = fact.LastValidatedAt
    };

    private static NebulaSemanticMemoryFact Map(NebulaSemanticMemoryEntity entity) => new(
        entity.Id,
        entity.UserId,
        entity.Scope,
        entity.Key,
        entity.Statement,
        entity.SourceEpisodeId,
        entity.Provenance,
        entity.Confidence,
        (NebulaSemanticMemoryStatus)entity.Status,
        entity.CreatedAt,
        entity.LastValidatedAt,
        (NebulaSemanticMemoryKind)entity.Kind,
        (NebulaMemorySensitivity)entity.Sensitivity,
        JsonSerializer.Deserialize<Guid[]>(entity.SourceEpisodeIdsJson, JsonOptions) ?? []);
}
