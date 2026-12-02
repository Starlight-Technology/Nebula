using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Nebula.Core.Autonomy;
using Nebula.Core.Identity;
using Nebula.Postgres.Context.Entities;

namespace Nebula.Postgres.Context;

public sealed class PostgresNebulaObjectiveStore(
    PostgresContext context,
    PostgresNebulaStateStore stateStore) : INebulaObjectiveStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<NebulaObjective?> GetAsync(Guid objectiveId, CancellationToken cancellationToken = default)
    {
        var entity = await context.NebulaObjectives.AsNoTracking()
            .SingleOrDefaultAsync(objective => objective.Id == objectiveId, cancellationToken);
        return entity is null ? null : Map(entity);
    }

    public async Task<IReadOnlyList<NebulaObjective>> GetRecentAsync(
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        var entities = await context.NebulaObjectives.AsNoTracking()
            .OrderByDescending(objective => objective.CreatedAt)
            .Take(Math.Clamp(limit, 1, 500))
            .ToListAsync(cancellationToken);
        return entities.Select(Map).ToList();
    }

    public async Task<NebulaObjective> CreateIfAbsentAsync(
        NebulaObjective objective,
        CancellationToken cancellationToken = default)
    {
        var existing = await context.NebulaObjectives.AsNoTracking()
            .SingleOrDefaultAsync(value => value.Id == objective.Id, cancellationToken);
        if (existing is not null)
        {
            return Map(existing);
        }

        var entity = Map(objective);
        if (entity.Version == Guid.Empty)
        {
            entity.Version = Guid.NewGuid();
        }

        context.NebulaObjectives.Add(entity);
        var auditEvent = await stateStore.AddObjectiveCreatedAuditAsync(objective, cancellationToken);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return Map(entity);
        }
        catch (DbUpdateException)
        {
            context.Entry(entity).State = EntityState.Detached;
            context.Entry(auditEvent).State = EntityState.Detached;
            foreach (var deletedAudit in context.ChangeTracker.Entries<NebulaStateAuditEntity>()
                         .Where(entry => entry.State == EntityState.Deleted)
                         .ToList())
            {
                deletedAudit.State = EntityState.Unchanged;
            }

            existing = await context.NebulaObjectives.AsNoTracking()
                .SingleOrDefaultAsync(value => value.Id == objective.Id, cancellationToken);
            if (existing is not null)
            {
                return Map(existing);
            }

            throw;
        }
    }

    public async Task<NebulaObjective?> UpdateAsync(
        NebulaObjective objective,
        CancellationToken cancellationToken = default)
    {
        var entity = await context.NebulaObjectives
            .SingleOrDefaultAsync(value => value.Id == objective.Id, cancellationToken);
        if (entity is null)
        {
            return null;
        }

        if (objective.Version != Guid.Empty && entity.Version != objective.Version)
        {
            throw new InvalidOperationException(
                "The objective was modified by another operation. Reload and try again.");
        }

        entity.Title = objective.Title;
        entity.Origin = (int)objective.Origin;
        entity.Status = (int)objective.Status;
        entity.SuccessCriteria = objective.SuccessCriteria;
        entity.DueAt = objective.DueAt;
        entity.Priority = objective.Priority;
        entity.DependsOnJson = JsonSerializer.Serialize(objective.Dependencies, JsonOptions);
        entity.EstimatedCost = objective.EstimatedCost;
        entity.WorkspaceRoot = objective.WorkspaceRoot;
        entity.ConversationId = objective.ConversationId;
        entity.InitiativeLevel = (int)objective.InitiativeLevel;
        entity.RiskClass = objective.RiskClass;
        entity.MaxAttempts = objective.MaxAttempts;
        entity.AttemptCount = objective.AttemptCount;
        entity.LastRunId = objective.LastRunId;
        entity.ApprovedAt = objective.ApprovedAt;
        entity.ApprovedBy = objective.ApprovedBy;
        entity.UserId = objective.UserId;

        if (objective.Version != Guid.Empty)
        {
            context.Entry(entity).Property(value => value.Version).OriginalValue = objective.Version;
        }

        entity.Version = Guid.NewGuid();
        await context.SaveChangesAsync(cancellationToken);
        return Map(entity);
    }

    public async Task<IReadOnlyList<NebulaObjective>> GetByStatusAsync(
        NebulaObjectiveStatus status,
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        var entities = await context.NebulaObjectives.AsNoTracking()
            .Where(objective => objective.Status == (int)status)
            .OrderByDescending(objective => objective.Priority)
            .ThenBy(objective => objective.CreatedAt)
            .Take(Math.Clamp(limit, 1, 500))
            .ToListAsync(cancellationToken);
        return entities.Select(Map).ToList();
    }

    public async Task<IReadOnlyList<NebulaObjective>> GetRunnableAsync(
        string userId,
        DateTimeOffset now,
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        var candidates = await context.NebulaObjectives.AsNoTracking()
            .Where(objective => objective.UserId == userId)
            .Where(objective => objective.Status == (int)NebulaObjectiveStatus.Ready)
            .Where(objective => objective.DueAt == null || objective.DueAt <= now)
            .OrderBy(objective => objective.CreatedAt)
            .Take(1000)
            .ToListAsync(cancellationToken);

        if (candidates.Count == 0)
        {
            return [];
        }

        var dependencyIds = candidates
            .SelectMany(candidate => Map(candidate).Dependencies)
            .Distinct()
            .ToList();
        var dependencyStatuses = dependencyIds.Count == 0
            ? new Dictionary<Guid, int>()
            : await context.NebulaObjectives.AsNoTracking()
                .Where(objective => dependencyIds.Contains(objective.Id))
                .ToDictionaryAsync(objective => objective.Id, objective => objective.Status, cancellationToken);

        return candidates
            .Where(candidate =>
            {
                var objective = Map(candidate);
                return objective.Dependencies.All(dependency =>
                    dependencyStatuses.TryGetValue(dependency, out var status)
                    && status == (int)NebulaObjectiveStatus.Completed);
            })
            .Select(Map)
            .OrderByDescending(objective => objective.GetSchedulingPriority(now))
            .ThenByDescending(objective => objective.Priority)
            .ThenBy(objective => objective.DueAt ?? DateTimeOffset.MaxValue)
            .ThenBy(objective => objective.CreatedAt)
            .Take(Math.Clamp(limit, 1, 500))
            .ToList();
    }

    public async Task<bool> DeleteAsync(Guid objectiveId, CancellationToken cancellationToken = default)
    {
        var deleted = await context.NebulaObjectives
            .Where(objective => objective.Id == objectiveId)
            .ExecuteDeleteAsync(cancellationToken);
        return deleted > 0;
    }

    private static NebulaObjectiveEntity Map(NebulaObjective objective) => new()
    {
        Id = objective.Id,
        Title = objective.Title,
        Origin = (int)objective.Origin,
        Status = (int)objective.Status,
        SuccessCriteria = objective.SuccessCriteria,
        CreatedAt = objective.CreatedAt,
        DueAt = objective.DueAt,
        Priority = objective.Priority,
        DependsOnJson = JsonSerializer.Serialize(objective.Dependencies, JsonOptions),
        EstimatedCost = objective.EstimatedCost,
        WorkspaceRoot = objective.WorkspaceRoot,
        ConversationId = objective.ConversationId,
        InitiativeLevel = (int)objective.InitiativeLevel,
        RiskClass = objective.RiskClass,
        MaxAttempts = objective.MaxAttempts,
        AttemptCount = objective.AttemptCount,
        LastRunId = objective.LastRunId,
        ApprovedAt = objective.ApprovedAt,
        ApprovedBy = objective.ApprovedBy,
        Version = objective.Version,
        UserId = objective.UserId
    };

    private static NebulaObjective Map(NebulaObjectiveEntity entity) => new(
        entity.Id,
        entity.Title,
        (NebulaObjectiveOrigin)entity.Origin,
        (NebulaObjectiveStatus)entity.Status,
        entity.SuccessCriteria,
        entity.CreatedAt,
        entity.DueAt,
        entity.Priority,
        ParseDependencies(entity.DependsOnJson),
        entity.EstimatedCost,
        entity.WorkspaceRoot,
        entity.ConversationId,
        (NebulaInitiativeLevel)entity.InitiativeLevel,
        entity.RiskClass,
        entity.MaxAttempts,
        entity.AttemptCount,
        entity.LastRunId,
        entity.ApprovedAt,
        entity.ApprovedBy,
        entity.Version,
        entity.UserId);

    private static IReadOnlyList<Guid> ParseDependencies(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<Guid>>(json, JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
