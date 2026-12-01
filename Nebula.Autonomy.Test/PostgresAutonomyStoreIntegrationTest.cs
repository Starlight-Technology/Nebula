using Microsoft.EntityFrameworkCore;
using Nebula.Core.Autonomy;
using Nebula.Core.Configuration;
using Nebula.Postgres.Context;
using Nebula.Services.Autonomy;

namespace Nebula.Autonomy.Test;

public sealed class PostgresAutonomyStoreIntegrationTest
{
    [Fact]
    public async Task jobs_settings_notifications_and_watch_survive_context_restart()
    {
        var connectionString = Environment.GetEnvironmentVariable("NEBULA_TEST_POSTGRES_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        var options = new DbContextOptionsBuilder<PostgresContext>()
            .UseNpgsql(connectionString)
            .Options;
        var now = DateTimeOffset.UtcNow;
        var job = new NebulaAutonomyJob(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "integration-user",
            "/tmp/nebula-autonomy-integration",
            NebulaAutonomyJobStatus.Queued,
            75,
            0,
            null,
            null,
            null,
            now,
            $"objective:{Guid.NewGuid():N}",
            null,
            null,
            NebulaBudget.ForProfile(AutonomyProfile.Standard),
            NebulaJobUsage.Empty,
            now,
            null,
            null);
        var settings = NebulaAutonomySettings.CreateDefault(
            "integration-user",
            "/tmp/nebula-autonomy-integration",
            AutonomyProfile.Autonomous,
            now) with
        {
            Enabled = true,
            Paused = false
        };
        var notification = new NebulaAutonomyNotification(
            Guid.NewGuid(),
            "integration-user",
            "/tmp/nebula-autonomy-integration",
            NebulaNotificationKind.Completed,
            NebulaNotificationSeverity.Success,
            "Job completed",
            "The integration job completed.",
            "objective:integration",
            job.ObjectiveId,
            job.Id,
            null,
            now,
            null);
        var watch = new NebulaWatchSubscription(
            Guid.NewGuid(),
            "integration-user",
            "/tmp/nebula-autonomy-integration",
            NebulaWatchSourceKind.File,
            "/tmp/nebula-autonomy-integration/watched.txt",
            "*.txt",
            Recursive: false,
            Enabled: true,
            DebounceSeconds: 10,
            PollIntervalSeconds: 30,
            LastFingerprint: "abc",
            LastTriggeredAt: now,
            LastCheckedAt: now,
            CreatedAt: now);

        await using (var context = new PostgresContext(options))
        {
            await context.Database.MigrateAsync();
            await context.Database.ExecuteSqlRawAsync(
                "TRUNCATE TABLE nebula_watch_events, nebula_watch_subscriptions, nebula_autonomy_notifications, nebula_autonomy_settings, nebula_autonomy_jobs;");
            var jobStore = new PostgresAutonomyJobStore(context);
            var settingsStore = new PostgresAutonomySettingsStore(context);
            var notificationStore = new PostgresAutonomyNotificationStore(context);
            var watchStore = new PostgresWatchSubscriptionStore(context);
            Assert.Equal(job.Id, (await jobStore.EnqueueAsync(job)).Id);
            Assert.Equal(job.Id, (await jobStore.EnqueueAsync(job with { Id = Guid.NewGuid() })).Id);
            await settingsStore.SaveAsync(settings);
            await notificationStore.AddAsync(notification);
            await watchStore.SaveAsync(watch);
            await watchStore.AddEventAsync(
                new NebulaWatchEvent(
                    Guid.NewGuid(),
                    watch.Id,
                    NebulaWatchEventKind.FileChanged,
                    "def",
                    "The watched file changed.",
                    now));

            var claimed = await jobStore.ClaimNextAsync("worker", now, TimeSpan.FromMinutes(2));
            Assert.NotNull(claimed);
            Assert.Equal(NebulaAutonomyJobStatus.Leased, claimed!.Status);
            Assert.True(await jobStore.HeartbeatAsync(
                job.Id,
                "worker",
                now.AddSeconds(30),
                TimeSpan.FromMinutes(2),
                new NebulaJobUsage(100, 50, 2048, 3, 2, 5000)));
        }

        await using (var restarted = new PostgresContext(options))
        {
            var jobStore = new PostgresAutonomyJobStore(restarted);
            var settingsStore = new PostgresAutonomySettingsStore(restarted);
            var notificationStore = new PostgresAutonomyNotificationStore(restarted);
            var watchStore = new PostgresWatchSubscriptionStore(restarted);

            var restoredJob = await jobStore.GetAsync(job.Id);
            Assert.NotNull(restoredJob);
            Assert.Equal(150, restoredJob!.Usage.TotalTokens);
            Assert.Equal(2048, restoredJob.Usage.NetworkBytes);
            Assert.Equal(settings.InitiativeLevel, (await settingsStore.GetAsync(
                settings.UserId,
                settings.Workspace))!.InitiativeLevel);
            var restoredNotification = Assert.Single(await notificationStore.GetRecentAsync(settings.UserId));
            Assert.Equal(notification.Id, restoredNotification.Id);
            var restoredWatch = await watchStore.GetAsync(watch.Id);
            Assert.Equal(watch.LastCheckedAt!.Value.UtcTicks / 10, restoredWatch!.LastCheckedAt!.Value.UtcTicks / 10);
            Assert.Single(await watchStore.GetEventsAsync(watch.Id));
        }
    }
}
