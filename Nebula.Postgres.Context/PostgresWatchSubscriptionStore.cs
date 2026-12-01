using Microsoft.EntityFrameworkCore;
using Nebula.Core.Autonomy;
using Nebula.Postgres.Context.Entities;

namespace Nebula.Postgres.Context;

public sealed class PostgresWatchSubscriptionStore(PostgresContext context) : IWatchSubscriptionStore
{
    public async Task<NebulaWatchSubscription?> GetAsync(
        Guid subscriptionId,
        CancellationToken cancellationToken = default)
    {
        var entity = await context.NebulaWatchSubscriptions.AsNoTracking()
            .SingleOrDefaultAsync(subscription => subscription.Id == subscriptionId, cancellationToken);
        return entity is null ? null : Map(entity);
    }

    public async Task<IReadOnlyList<NebulaWatchSubscription>> ListAsync(
        string userId,
        CancellationToken cancellationToken = default)
    {
        var entities = await context.NebulaWatchSubscriptions.AsNoTracking()
            .Where(subscription => subscription.UserId == userId)
            .OrderByDescending(subscription => subscription.CreatedAt)
            .ToListAsync(cancellationToken);
        return entities.Select(Map).ToList();
    }

    public async Task<NebulaWatchSubscription> SaveAsync(
        NebulaWatchSubscription subscription,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        if (!subscription.IsValid(out var error))
        {
            throw new ArgumentException(error, nameof(subscription));
        }

        var entity = await context.NebulaWatchSubscriptions
            .SingleOrDefaultAsync(value => value.Id == subscription.Id, cancellationToken);
        if (entity is null)
        {
            entity = new NebulaWatchSubscriptionEntity { Id = subscription.Id };
            context.NebulaWatchSubscriptions.Add(entity);
        }

        entity.UserId = subscription.UserId;
        entity.Workspace = subscription.Workspace;
        entity.Kind = (int)subscription.Kind;
        entity.Target = subscription.Target;
        entity.Filter = subscription.Filter;
        entity.Recursive = subscription.Recursive;
        entity.Enabled = subscription.Enabled;
        entity.DebounceSeconds = subscription.DebounceSeconds;
        entity.PollIntervalSeconds = subscription.PollIntervalSeconds;
        entity.LastFingerprint = subscription.LastFingerprint;
        entity.LastTriggeredAt = subscription.LastTriggeredAt;
        entity.LastCheckedAt = subscription.LastCheckedAt;
        entity.CreatedAt = subscription.CreatedAt;

        await context.SaveChangesAsync(cancellationToken);
        return Map(entity);
    }

    public async Task DeleteAsync(Guid subscriptionId, CancellationToken cancellationToken = default)
    {
        await context.NebulaWatchSubscriptions
            .Where(subscription => subscription.Id == subscriptionId)
            .ExecuteDeleteAsync(cancellationToken);
    }

    public async Task AddEventAsync(
        NebulaWatchEvent watchEvent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(watchEvent);
        if (!watchEvent.IsValid(out var error))
        {
            throw new ArgumentException(error, nameof(watchEvent));
        }

        context.NebulaWatchEvents.Add(new NebulaWatchEventEntity
        {
            Id = watchEvent.Id,
            SubscriptionId = watchEvent.SubscriptionId,
            Kind = (int)watchEvent.Kind,
            Fingerprint = watchEvent.Fingerprint,
            Summary = watchEvent.Summary,
            OccurredAt = watchEvent.OccurredAt
        });
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<NebulaWatchEvent>> GetEventsAsync(
        Guid subscriptionId,
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        var entities = await context.NebulaWatchEvents.AsNoTracking()
            .Where(watchEvent => watchEvent.SubscriptionId == subscriptionId)
            .OrderByDescending(watchEvent => watchEvent.OccurredAt)
            .Take(Math.Clamp(limit, 1, 500))
            .ToListAsync(cancellationToken);
        return entities
            .Select(entity => new NebulaWatchEvent(
                entity.Id,
                entity.SubscriptionId,
                (NebulaWatchEventKind)entity.Kind,
                entity.Fingerprint,
                entity.Summary,
                entity.OccurredAt))
            .ToList();
    }

    private static NebulaWatchSubscription Map(NebulaWatchSubscriptionEntity entity) => new(
        entity.Id,
        entity.UserId,
        entity.Workspace,
        (NebulaWatchSourceKind)entity.Kind,
        entity.Target,
        entity.Filter,
        entity.Recursive,
        entity.Enabled,
        entity.DebounceSeconds,
        entity.PollIntervalSeconds,
        entity.LastFingerprint,
        entity.LastTriggeredAt,
        entity.LastCheckedAt,
        entity.CreatedAt);
}
