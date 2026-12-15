using Nebula.Core.Autonomy;

namespace Nebula.Services.Autonomy;

public sealed class InMemoryAutonomyJobStore : IAutonomyJobStore
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Dictionary<Guid, NebulaAutonomyJob> jobs = [];

    public async Task<NebulaAutonomyJob> EnqueueAsync(
        NebulaAutonomyJob job,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (!job.IsValid(out var error))
        {
            throw new ArgumentException(error, nameof(job));
        }

        await gate.WaitAsync(cancellationToken);
        try
        {
            var existing = jobs.Values
                .Where(candidate => !candidate.IsTerminal
                    && candidate.DeduplicationKey == job.DeduplicationKey)
                .OrderByDescending(candidate => candidate.CreatedAt)
                .FirstOrDefault();
            if (existing is not null)
            {
                return existing;
            }

            jobs[job.Id] = job;
            return job;
        }
        finally { gate.Release(); }
    }

    public async Task<NebulaAutonomyJob?> ClaimNextAsync(
        string userId,
        string workerId,
        DateTimeOffset now,
        TimeSpan leaseDuration,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentException.ThrowIfNullOrWhiteSpace(workerId);
        await gate.WaitAsync(cancellationToken);
        try
        {
            var next = jobs.Values
                .Where(job => job.UserId == userId
                    && job.Status == NebulaAutonomyJobStatus.Queued
                    && job.AvailableAt <= now)
                .OrderByDescending(job => job.Priority)
                .ThenBy(job => job.CreatedAt)
                .FirstOrDefault();
            if (next is null)
            {
                return null;
            }

            var leased = next with
            {
                Status = NebulaAutonomyJobStatus.Leased,
                LeaseOwner = workerId,
                LeaseExpiresAt = now + leaseDuration,
                HeartbeatAt = now,
                StartedAt = next.StartedAt ?? now
            };
            jobs[leased.Id] = leased;
            return leased;
        }
        finally { gate.Release(); }
    }

    public async Task<bool> HeartbeatAsync(
        Guid jobId,
        string workerId,
        DateTimeOffset now,
        TimeSpan leaseDuration,
        NebulaJobUsage? usage = null,
        CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (!jobs.TryGetValue(jobId, out var job)
                || job.LeaseOwner != workerId
                || job.LeaseExpiresAt is null || job.LeaseExpiresAt <= now
                || job.IsTerminal)
            {
                return false;
            }

            jobs[jobId] = job with
            {
                HeartbeatAt = now,
                LeaseExpiresAt = now + leaseDuration,
                Usage = usage ?? job.Usage
            };
            return true;
        }
        finally { gate.Release(); }
    }

    public async Task<NebulaAutonomyJob?> GetAsync(
        Guid jobId,
        CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try { return jobs.GetValueOrDefault(jobId); }
        finally { gate.Release(); }
    }

    public async Task<IReadOnlyList<NebulaAutonomyJob>> GetRecentAsync(
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            return jobs.Values
                .OrderByDescending(job => job.CreatedAt)
                .Take(Math.Clamp(limit, 1, 500))
                .ToList();
        }
        finally { gate.Release(); }
    }

    public async Task<IReadOnlyList<NebulaAutonomyJob>> GetActiveAsync(
        string userId,
        CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            return jobs.Values
                .Where(job => job.UserId == userId && !job.IsTerminal)
                .OrderByDescending(job => job.Priority)
                .ThenBy(job => job.CreatedAt)
                .ToList();
        }
        finally { gate.Release(); }
    }

    public async Task<IReadOnlyList<NebulaAutonomyJob>> GetByObjectiveAsync(
        Guid objectiveId,
        CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            return jobs.Values
                .Where(job => job.ObjectiveId == objectiveId)
                .OrderByDescending(job => job.CreatedAt)
                .ToList();
        }
        finally { gate.Release(); }
    }

    public async Task<IReadOnlyList<NebulaAutonomyJob>> GetByStatusAsync(
        string userId,
        NebulaAutonomyJobStatus status,
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            return jobs.Values
                .Where(job => job.UserId == userId && job.Status == status)
                .OrderByDescending(job => job.CreatedAt)
                .Take(Math.Clamp(limit, 1, 500))
                .ToList();
        }
        finally { gate.Release(); }
    }

    public async Task<NebulaAutonomyJob?> UpdateAsync(
        NebulaAutonomyJob job,
        string? expectedLeaseOwner = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (!job.IsValid(out var error))
        {
            throw new ArgumentException(error, nameof(job));
        }

        await gate.WaitAsync(cancellationToken);
        try
        {
            if (!jobs.TryGetValue(job.Id, out var existing))
            {
                return null;
            }

            if (existing.IsTerminal
                || (expectedLeaseOwner is not null && existing.LeaseOwner != expectedLeaseOwner))
            {
                return null;
            }

            jobs[job.Id] = job;
            return job;
        }
        finally { gate.Release(); }
    }

    public async Task<IReadOnlyList<NebulaAutonomyJob>> RecoverExpiredLeasesAsync(
        string userId,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            var expired = jobs.Values
                .Where(job => job.UserId == userId && job.IsLeaseExpired(now))
                .ToList();
            foreach (var job in expired)
            {
                jobs[job.Id] = job with
                {
                    Status = NebulaAutonomyJobStatus.Abandoned,
                    LeaseOwner = null,
                    LeaseExpiresAt = null,
                    FinishedAt = now,
                    LastError = "The worker lease expired before the job completed."
                };
            }

            return expired.Select(job => jobs[job.Id]).ToList();
        }
        finally { gate.Release(); }
    }

    public async Task<int> CountStartedSinceAsync(
        string userId,
        DateTimeOffset since,
        CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            return jobs.Values.Count(job =>
                job.UserId == userId
                && job.StartedAt is { } started
                && started >= since);
        }
        finally { gate.Release(); }
    }

    public async Task<int> CountActiveAsync(
        string userId,
        CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            return jobs.Values.Count(job => job.UserId == userId
                && job.Status is NebulaAutonomyJobStatus.Leased
                    or NebulaAutonomyJobStatus.Running
                    or NebulaAutonomyJobStatus.WaitingApproval);
        }
        finally { gate.Release(); }
    }

    public async Task<int> DeleteFinishedBeforeAsync(
        DateTimeOffset cutoff,
        CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            var ids = jobs.Values
                .Where(job => job.IsTerminal && job.FinishedAt is { } finished && finished < cutoff)
                .Select(job => job.Id)
                .ToList();
            foreach (var id in ids)
            {
                jobs.Remove(id);
            }

            return ids.Count;
        }
        finally { gate.Release(); }
    }
}

public sealed class InMemoryAutonomySettingsStore : IAutonomySettingsStore
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Dictionary<(string UserId, string Workspace), NebulaAutonomySettings> settings = [];

    public async Task<NebulaAutonomySettings?> GetAsync(
        string userId,
        string workspace,
        CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            return settings.GetValueOrDefault((userId, workspace ?? string.Empty))
                ?? settings.GetValueOrDefault((userId, string.Empty));
        }
        finally { gate.Release(); }
    }

    public async Task<NebulaAutonomySettings> SaveAsync(
        NebulaAutonomySettings value,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(value);
        value = value.Normalize();
        if (!value.IsValid(out var error))
        {
            throw new ArgumentException(error, nameof(value));
        }

        await gate.WaitAsync(cancellationToken);
        try
        {
            settings[(value.UserId, value.Workspace)] = value;
            return value;
        }
        finally { gate.Release(); }
    }

    public async Task DeleteAsync(
        string userId,
        string workspace,
        CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try { settings.Remove((userId, workspace ?? string.Empty)); }
        finally { gate.Release(); }
    }
}

public sealed class InMemoryAutonomyNotificationStore : IAutonomyNotificationStore
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Dictionary<Guid, NebulaAutonomyNotification> notifications = [];

    public async Task AddAsync(
        NebulaAutonomyNotification notification,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(notification);
        if (!notification.IsValid(out var error))
        {
            throw new ArgumentException(error, nameof(notification));
        }

        await gate.WaitAsync(cancellationToken);
        try { notifications[notification.Id] = notification; }
        finally { gate.Release(); }
    }

    public async Task<IReadOnlyList<NebulaAutonomyNotification>> GetRecentAsync(
        string userId,
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            return notifications.Values
                .Where(notification => notification.UserId == userId)
                .OrderByDescending(notification => notification.CreatedAt)
                .Take(Math.Clamp(limit, 1, 500))
                .ToList();
        }
        finally { gate.Release(); }
    }

    public async Task MarkReadAsync(
        Guid notificationId,
        DateTimeOffset readAt,
        CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (notifications.TryGetValue(notificationId, out var notification))
            {
                notifications[notificationId] = notification with { ReadAt = readAt };
            }
        }
        finally { gate.Release(); }
    }

    public async Task MarkAllReadAsync(
        string userId,
        DateTimeOffset readAt,
        CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            foreach (var notification in notifications.Values
                         .Where(value => value.UserId == userId && value.ReadAt is null)
                         .ToList())
            {
                notifications[notification.Id] = notification with { ReadAt = readAt };
            }
        }
        finally { gate.Release(); }
    }

    public async Task DeleteAsync(Guid notificationId, CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try { notifications.Remove(notificationId); }
        finally { gate.Release(); }
    }
}

public sealed class InMemoryWatchSubscriptionStore : IWatchSubscriptionStore
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Dictionary<Guid, NebulaWatchSubscription> subscriptions = [];
    private readonly Dictionary<Guid, List<NebulaWatchEvent>> events = [];

    public async Task<NebulaWatchSubscription?> GetAsync(
        Guid subscriptionId,
        CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try { return subscriptions.GetValueOrDefault(subscriptionId); }
        finally { gate.Release(); }
    }

    public async Task<IReadOnlyList<NebulaWatchSubscription>> ListAsync(
        string userId,
        CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            return subscriptions.Values
                .Where(subscription => subscription.UserId == userId)
                .OrderByDescending(subscription => subscription.CreatedAt)
                .ToList();
        }
        finally { gate.Release(); }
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

        await gate.WaitAsync(cancellationToken);
        try
        {
            subscriptions[subscription.Id] = subscription;
            return subscription;
        }
        finally { gate.Release(); }
    }

    public async Task DeleteAsync(Guid subscriptionId, CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            subscriptions.Remove(subscriptionId);
            events.Remove(subscriptionId);
        }
        finally { gate.Release(); }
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

        await gate.WaitAsync(cancellationToken);
        try
        {
            if (!events.TryGetValue(watchEvent.SubscriptionId, out var list))
            {
                list = [];
                events[watchEvent.SubscriptionId] = list;
            }

            list.Add(watchEvent);
        }
        finally { gate.Release(); }
    }

    public async Task<IReadOnlyList<NebulaWatchEvent>> GetEventsAsync(
        Guid subscriptionId,
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            return events.TryGetValue(subscriptionId, out var list)
                ? list.OrderByDescending(value => value.OccurredAt)
                    .Take(Math.Clamp(limit, 1, 500))
                    .ToList()
                : [];
        }
        finally { gate.Release(); }
    }
}
