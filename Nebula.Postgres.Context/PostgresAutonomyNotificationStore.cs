using Microsoft.EntityFrameworkCore;
using Nebula.Core.Autonomy;
using Nebula.Postgres.Context.Entities;

namespace Nebula.Postgres.Context;

public sealed class PostgresAutonomyNotificationStore(PostgresContext context) : IAutonomyNotificationStore
{
    public async Task AddAsync(
        NebulaAutonomyNotification notification,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(notification);
        if (!notification.IsValid(out var error))
        {
            throw new ArgumentException(error, nameof(notification));
        }

        context.NebulaAutonomyNotifications.Add(new NebulaAutonomyNotificationEntity
        {
            Id = notification.Id,
            UserId = notification.UserId,
            Workspace = notification.Workspace,
            Kind = (int)notification.Kind,
            Severity = (int)notification.Severity,
            Title = notification.Title,
            Message = notification.Message,
            GroupKey = notification.GroupKey,
            ObjectiveId = notification.ObjectiveId,
            JobId = notification.JobId,
            RunId = notification.RunId,
            CreatedAt = notification.CreatedAt,
            ReadAt = notification.ReadAt
        });
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<NebulaAutonomyNotification>> GetRecentAsync(
        string userId,
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        var entities = await context.NebulaAutonomyNotifications.AsNoTracking()
            .Where(notification => notification.UserId == userId)
            .OrderByDescending(notification => notification.CreatedAt)
            .Take(Math.Clamp(limit, 1, 500))
            .ToListAsync(cancellationToken);
        return entities.Select(Map).ToList();
    }

    public async Task MarkReadAsync(
        Guid notificationId,
        DateTimeOffset readAt,
        CancellationToken cancellationToken = default)
    {
        await context.NebulaAutonomyNotifications
            .Where(notification => notification.Id == notificationId)
            .ExecuteUpdateAsync(
                update => update.SetProperty(notification => notification.ReadAt, readAt),
                cancellationToken);
    }

    public async Task MarkAllReadAsync(
        string userId,
        DateTimeOffset readAt,
        CancellationToken cancellationToken = default)
    {
        await context.NebulaAutonomyNotifications
            .Where(notification => notification.UserId == userId && notification.ReadAt == null)
            .ExecuteUpdateAsync(
                update => update.SetProperty(notification => notification.ReadAt, readAt),
                cancellationToken);
    }

    public async Task DeleteAsync(Guid notificationId, CancellationToken cancellationToken = default)
    {
        await context.NebulaAutonomyNotifications
            .Where(notification => notification.Id == notificationId)
            .ExecuteDeleteAsync(cancellationToken);
    }

    private static NebulaAutonomyNotification Map(NebulaAutonomyNotificationEntity entity) => new(
        entity.Id,
        entity.UserId,
        entity.Workspace,
        (NebulaNotificationKind)entity.Kind,
        (NebulaNotificationSeverity)entity.Severity,
        entity.Title,
        entity.Message,
        entity.GroupKey,
        entity.ObjectiveId,
        entity.JobId,
        entity.RunId,
        entity.CreatedAt,
        entity.ReadAt);
}
