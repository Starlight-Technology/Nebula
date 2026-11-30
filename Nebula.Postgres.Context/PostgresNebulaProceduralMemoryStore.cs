using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Nebula.Core.Identity;
using Nebula.Postgres.Context.Entities;

namespace Nebula.Postgres.Context;

public sealed class PostgresNebulaProceduralMemoryStore(PostgresContext context) : INebulaProceduralMemoryStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<NebulaProceduralMemory?> GetAsync(
        string userId,
        Guid procedureId,
        CancellationToken cancellationToken = default)
    {
        var entity = await context.NebulaProceduralMemories.AsNoTracking()
            .FirstOrDefaultAsync(item => item.UserId == userId && item.Id == procedureId, cancellationToken);
        return entity is null ? null : Map(entity);
    }

    public async Task<IReadOnlyList<NebulaProceduralMemory>> GetRecentAsync(
        string userId,
        string? workspace = null,
        NebulaProceduralMemoryStatus? status = null,
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        var query = context.NebulaProceduralMemories.AsNoTracking().Where(item => item.UserId == userId);
        if (workspace is not null)
        {
            query = query.Where(item => item.Workspace == workspace);
        }

        if (status is not null)
        {
            query = query.Where(item => item.Status == (int)status.Value);
        }

        var entities = await query.OrderByDescending(item => item.CreatedAt)
            .Take(Math.Clamp(limit, 1, 500))
            .ToListAsync(cancellationToken);
        return entities.Select(Map).ToList();
    }

    public async Task<IReadOnlyList<NebulaProceduralMemory>> GetBySourceEpisodeAsync(
        string userId,
        Guid episodeId,
        CancellationToken cancellationToken = default)
    {
        var candidates = await context.NebulaProceduralMemories.AsNoTracking()
            .Where(item => item.UserId == userId)
            .ToListAsync(cancellationToken);
        return candidates
            .Where(item => (JsonSerializer.Deserialize<Guid[]>(item.SourceEpisodeIdsJson, JsonOptions) ?? [])
                .Contains(episodeId))
            .OrderByDescending(item => item.CreatedAt)
            .Select(Map)
            .ToList();
    }

    public async Task<NebulaProceduralMemory> SaveProposalIfAbsentAsync(
        NebulaProceduralMemory procedure,
        CancellationToken cancellationToken = default)
    {
        if (!procedure.IsValid(out var error) || procedure.Status != NebulaProceduralMemoryStatus.Proposed)
        {
            throw new InvalidOperationException($"Invalid procedural memory proposal: {error}");
        }

        var existing = await context.NebulaProceduralMemories.AsNoTracking()
            .FirstOrDefaultAsync(item => item.UserId == procedure.UserId
                && item.Workspace == procedure.Workspace && item.Key == procedure.Key, cancellationToken);
        if (existing is not null)
        {
            return Map(existing);
        }

        context.NebulaProceduralMemories.Add(Map(procedure));
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return procedure;
        }
        catch (DbUpdateException)
        {
            context.Entry(context.NebulaProceduralMemories.Local.First(item => item.Id == procedure.Id)).State = EntityState.Detached;
            var winner = await context.NebulaProceduralMemories.AsNoTracking()
                .FirstOrDefaultAsync(item => item.UserId == procedure.UserId
                    && item.Workspace == procedure.Workspace && item.Key == procedure.Key, cancellationToken);
            if (winner is null)
            {
                throw;
            }

            return Map(winner);
        }
    }

    public async Task<NebulaProceduralMemory?> SetStatusAsync(
        string userId,
        Guid procedureId,
        NebulaProceduralMemoryStatus status,
        DateTimeOffset? validatedAt = null,
        CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(status) || status == NebulaProceduralMemoryStatus.Proposed)
        {
            throw new ArgumentOutOfRangeException(nameof(status));
        }

        var entity = await context.NebulaProceduralMemories
            .FirstOrDefaultAsync(item => item.UserId == userId && item.Id == procedureId, cancellationToken);
        if (entity is null)
        {
            return null;
        }

        var currentStatus = (NebulaProceduralMemoryStatus)entity.Status;
        if (currentStatus == NebulaProceduralMemoryStatus.Rejected
            || (currentStatus == NebulaProceduralMemoryStatus.Confirmed
                && status is not NebulaProceduralMemoryStatus.Confirmed and not NebulaProceduralMemoryStatus.NeedsRevalidation))
        {
            return Map(entity);
        }

        entity.Status = (int)status;
        if (status == NebulaProceduralMemoryStatus.Confirmed)
        {
            entity.LastValidatedAt = validatedAt ?? DateTimeOffset.UtcNow;
        }

        await context.SaveChangesAsync(cancellationToken);
        return Map(entity);
    }

    public async Task<int> DeleteAllAsync(string userId, CancellationToken cancellationToken = default)
    {
        return await context.NebulaProceduralMemories.Where(item => item.UserId == userId)
            .ExecuteDeleteAsync(cancellationToken);
    }

    public async Task<bool> DeleteAsync(string userId, Guid procedureId, CancellationToken cancellationToken = default) =>
        await context.NebulaProceduralMemories.Where(item => item.UserId == userId && item.Id == procedureId)
            .ExecuteDeleteAsync(cancellationToken) > 0;

    public async Task<int> DeleteBySourceEpisodeAsync(
        string userId,
        Guid episodeId,
        CancellationToken cancellationToken = default)
    {
        var candidates = await context.NebulaProceduralMemories.AsNoTracking()
            .Where(item => item.UserId == userId)
            .Select(item => new { item.Id, item.SourceEpisodeIdsJson })
            .ToListAsync(cancellationToken);
        var ids = candidates.Where(item =>
                (JsonSerializer.Deserialize<Guid[]>(item.SourceEpisodeIdsJson, JsonOptions) ?? [])
                .Contains(episodeId))
            .Select(item => item.Id)
            .ToArray();
        if (ids.Length == 0)
        {
            return 0;
        }

        return await context.NebulaProceduralMemories.Where(item => item.UserId == userId && ids.Contains(item.Id))
            .ExecuteDeleteAsync(cancellationToken);
    }

    private static NebulaProceduralMemoryEntity Map(NebulaProceduralMemory procedure) => new()
    {
        Id = procedure.Id,
        UserId = procedure.UserId,
        Workspace = procedure.Workspace,
        Key = procedure.Key,
        Name = procedure.Name,
        PreconditionsJson = JsonSerializer.Serialize(procedure.Preconditions, JsonOptions),
        StepsJson = JsonSerializer.Serialize(procedure.Steps, JsonOptions),
        Risk = (int)procedure.Risk,
        RiskNotesJson = JsonSerializer.Serialize(procedure.RiskNotes, JsonOptions),
        Version = procedure.Version,
        SourceEpisodeIdsJson = JsonSerializer.Serialize(procedure.SourceEpisodeIds, JsonOptions),
        EvidenceJson = JsonSerializer.Serialize(procedure.Evidence, JsonOptions),
        Confidence = procedure.Confidence,
        Status = (int)procedure.Status,
        Sensitivity = (int)procedure.Sensitivity,
        CreatedAt = procedure.CreatedAt,
        LastValidatedAt = procedure.LastValidatedAt
    };

    private static NebulaProceduralMemory Map(NebulaProceduralMemoryEntity entity) => new(
        entity.Id,
        entity.UserId,
        entity.Workspace,
        entity.Key,
        entity.Name,
        JsonSerializer.Deserialize<string[]>(entity.PreconditionsJson, JsonOptions) ?? [],
        JsonSerializer.Deserialize<string[]>(entity.StepsJson, JsonOptions) ?? [],
        (NebulaProcedureRisk)entity.Risk,
        JsonSerializer.Deserialize<string[]>(entity.RiskNotesJson, JsonOptions) ?? [],
        entity.Version,
        JsonSerializer.Deserialize<Guid[]>(entity.SourceEpisodeIdsJson, JsonOptions) ?? [],
        JsonSerializer.Deserialize<string[]>(entity.EvidenceJson, JsonOptions) ?? [],
        entity.Confidence,
        (NebulaProceduralMemoryStatus)entity.Status,
        entity.CreatedAt,
        entity.LastValidatedAt,
        (NebulaMemorySensitivity)entity.Sensitivity);
}
