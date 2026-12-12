using Microsoft.Extensions.Logging;
using Nebula.Core.Autonomy;

namespace Nebula.Autonomy;

public sealed class FilteredAutonomyNotificationStore(
    IAutonomyNotificationStore inner,
    IAutonomySettingsStore settingsStore,
    ILogger<FilteredAutonomyNotificationStore> logger) : IAutonomyNotificationStore
{
    public async Task AddAsync(
        NebulaAutonomyNotification notification,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var settings = await settingsStore.GetAsync(
                notification.UserId,
                notification.Workspace,
                cancellationToken);
            if (settings is not null
                && !settings.ShouldNotify(notification.Kind, notification.Severity, notification.CreatedAt))
            {
                return;
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(
                exception,
                "Could not apply notification preferences for user {UserId}",
                notification.UserId);
        }

        await inner.AddAsync(notification, cancellationToken);
    }

    public Task<IReadOnlyList<NebulaAutonomyNotification>> GetRecentAsync(
        string userId,
        int limit = 100,
        CancellationToken cancellationToken = default) =>
        inner.GetRecentAsync(userId, limit, cancellationToken);

    public Task MarkReadAsync(
        Guid notificationId,
        DateTimeOffset readAt,
        CancellationToken cancellationToken = default) =>
        inner.MarkReadAsync(notificationId, readAt, cancellationToken);

    public Task MarkAllReadAsync(
        string userId,
        DateTimeOffset readAt,
        CancellationToken cancellationToken = default) =>
        inner.MarkAllReadAsync(userId, readAt, cancellationToken);

    public Task DeleteAsync(Guid notificationId, CancellationToken cancellationToken = default) =>
        inner.DeleteAsync(notificationId, cancellationToken);
}
