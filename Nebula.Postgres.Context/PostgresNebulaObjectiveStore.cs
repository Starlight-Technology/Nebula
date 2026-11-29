using Microsoft.EntityFrameworkCore;
using Nebula.Core.Identity;
using Nebula.Postgres.Context.Entities;

namespace Nebula.Postgres.Context;

public sealed class PostgresNebulaObjectiveStore(
    PostgresContext context,
    PostgresNebulaStateStore stateStore) : INebulaObjectiveStore
{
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

    private static NebulaObjectiveEntity Map(NebulaObjective objective) => new()
    {
        Id = objective.Id,
        Title = objective.Title,
        Origin = (int)objective.Origin,
        Status = (int)objective.Status,
        SuccessCriteria = objective.SuccessCriteria,
        CreatedAt = objective.CreatedAt,
        DueAt = objective.DueAt
    };

    private static NebulaObjective Map(NebulaObjectiveEntity entity) => new(
        entity.Id,
        entity.Title,
        (NebulaObjectiveOrigin)entity.Origin,
        (NebulaObjectiveStatus)entity.Status,
        entity.SuccessCriteria,
        entity.CreatedAt,
        entity.DueAt);
}
