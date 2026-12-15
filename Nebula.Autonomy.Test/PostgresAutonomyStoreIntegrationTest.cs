using Microsoft.EntityFrameworkCore;
using Nebula.Core.Agent;
using Nebula.Core.Autonomy;
using Nebula.Core.Configuration;
using Nebula.Core.Identity;
using Nebula.Postgres.Context;
using Nebula.Services.Autonomy;

namespace Nebula.Autonomy.Test;

public sealed class PostgresAutonomyStoreIntegrationTest
{
    [PostgresFact]
    public async Task Concurrent_presence_writers_preserve_the_latest_state_and_heartbeat()
    {
        var options = new DbContextOptionsBuilder<PostgresContext>()
            .UseNpgsql(PostgresTestDatabase.ConnectionString).Options;
        await using var first = new PostgresContext(options);
        await using var second = new PostgresContext(options);
        await Task.WhenAll(PostgresDatabaseInitializer.InitializeAsync(first),
            PostgresDatabaseInitializer.InitializeAsync(second));
        var a = new PostgresNebulaPresenceStore(first);
        var b = new PostgresNebulaPresenceStore(second);
        var scope = NebulaPresenceScope.Create(Guid.NewGuid().ToString("N"), "/tmp", "worker");
        var now = DateTimeOffset.UtcNow;
        var earlier = new NebulaPresenceRecord(scope, new NebulaPresenceState(
            NebulaPresenceStatus.Idle, null, null, now, now, "Started", now));
        var later = new NebulaPresenceRecord(scope, new NebulaPresenceState(
            NebulaPresenceStatus.Working, "Inspect", null, now.AddSeconds(1), now.AddSeconds(1),
            "Started work", now.AddSeconds(1)));
        await Task.WhenAll(a.SaveAsync(earlier), b.SaveAsync(later));
        await a.SaveAsync(earlier);
        await b.HeartbeatAsync(scope, now.AddSeconds(5));
        await a.HeartbeatAsync(scope, now.AddSeconds(2));
        var result = await a.GetAsync(scope);
        Assert.Equal(NebulaPresenceStatus.Working, result!.State.Status);
        Assert.Equal(now.AddSeconds(5), result.State.HeartbeatAt);
        await a.DeleteAsync(scope);
        Assert.Null(await b.GetAsync(scope));
    }

    [PostgresTheory]
    [InlineData(NebulaAutonomyJobStatus.Completed, NebulaObjectiveStatus.Completed)]
    [InlineData(NebulaAutonomyJobStatus.Failed, NebulaObjectiveStatus.Failed)]
    [InlineData(NebulaAutonomyJobStatus.Cancelled, NebulaObjectiveStatus.Paused)]
    public async Task Recovery_repairs_only_the_matching_stale_run_once(
        NebulaAutonomyJobStatus outcome, NebulaObjectiveStatus expected)
    {
        var connection = PostgresTestDatabase.ConnectionString;

        var options = new DbContextOptionsBuilder<PostgresContext>().UseNpgsql(connection).Options;
        var user = $"recovery-{Guid.NewGuid():N}";
        var now = DateTimeOffset.UtcNow;
        var runId = Guid.NewGuid();
        var objective = new NebulaObjective(Guid.NewGuid(), "Inspect files", NebulaObjectiveOrigin.UserDelegated,
            NebulaObjectiveStatus.Running, "Verified", now, LastRunId: runId, UserId: user);
        var job = new NebulaAutonomyJob(Guid.NewGuid(), objective.Id, user, "/tmp", outcome, 50, 0,
            null, null, null, now, user, runId, null, NebulaBudget.ForProfile(AutonomyProfile.Standard),
            NebulaJobUsage.Empty, now, now, now);
        await using (var initial = new PostgresContext(options))
        {
            await initial.Database.MigrateAsync();
            var objectives = new PostgresNebulaObjectiveStore(initial, new PostgresNebulaStateStore(initial));
            objective = await objectives.CreateIfAbsentAsync(objective);
            var jobs = new PostgresAutonomyJobStore(initial);
            await jobs.EnqueueAsync(job);
            var unrelated = await objectives.CreateIfAbsentAsync(objective with
            {
                Id = Guid.NewGuid(), LastRunId = Guid.NewGuid(), Version = Guid.NewGuid()
            });
            await jobs.EnqueueAsync(job with
            {
                Id = Guid.NewGuid(), ObjectiveId = unrelated.Id, DeduplicationKey = user + "-old"
            });
        }

        await using var restarted = new PostgresContext(options);
        var recovery = new PostgresAutonomyObjectiveRecovery(restarted);
        Assert.Equal(0, await recovery.ReconcileAsync(user, now.AddMinutes(-1)));
        Assert.Equal(0, await recovery.ReconcileAsync(user + "-other", now.AddMinutes(1)));
        Assert.Equal(1, await recovery.ReconcileAsync(user, now.AddMinutes(1)));
        Assert.Equal(0, await recovery.ReconcileAsync(user, now.AddMinutes(1)));
        var store = new PostgresNebulaObjectiveStore(restarted, new PostgresNebulaStateStore(restarted));
        var restored = await store.GetAsync(objective.Id);
        Assert.Equal(expected, restored!.Status);
        Assert.NotEqual(objective.Version, restored.Version);
        Assert.Equal(runId, restored.LastRunId);
    }

    [PostgresFact]
    public async Task Worker_observes_completion_saved_by_another_context()
    {
        var connection = PostgresTestDatabase.ConnectionString;

        var options = new DbContextOptionsBuilder<PostgresContext>().UseNpgsql(connection).Options;
        await using var workerContext = new PostgresContext(options);
        await workerContext.Database.MigrateAsync();
        await using var executorContext = new PostgresContext(options);
        var worker = new PostgresAgentRunStore(workerContext);
        var executor = new PostgresAgentRunStore(executorContext);
        var run = new AgentRun(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "List files", "test",
            "Running", DateTimeOffset.UtcNow, null, null, false, [], Artifacts: [], Approvals: []);
        await worker.SaveRunAsync(run);
        Assert.Equal("Running", (await worker.GetRunAsync(run.Id))!.Status);
        await executor.SaveRunAsync(run with
        {
            Status = "Completed", FinishedAt = DateTimeOffset.UtcNow, Response = "Files listed."
        });

        Assert.Equal("Completed", (await worker.GetRunAsync(run.Id))!.Status);
        var history = await worker.GetRunsByConversationAsync(run.ConversationId);
        Assert.Equal("Files listed.", Assert.Single(history).Response);
        Assert.Empty(await worker.GetUnfinishedRunsAsync(run.ConversationId));
    }

    [PostgresFact]
    public async Task jobs_settings_notifications_and_watch_survive_context_restart()
    {
        var connectionString = PostgresTestDatabase.ConnectionString;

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
            Paused = false,
            MutedNotificationKinds = [NebulaNotificationKind.Info]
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

            var claimed = await jobStore.ClaimNextAsync(job.UserId, "worker", now, TimeSpan.FromMinutes(2));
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
            var restoredSettings = await settingsStore.GetAsync(settings.UserId, settings.Workspace);
            Assert.Equal(settings.InitiativeLevel, restoredSettings!.InitiativeLevel);
            Assert.Contains(NebulaNotificationKind.Info, restoredSettings.MutedNotificationKinds!);
            var restoredNotification = Assert.Single(await notificationStore.GetRecentAsync(settings.UserId));
            Assert.Equal(notification.Id, restoredNotification.Id);
            var restoredWatch = await watchStore.GetAsync(watch.Id);
            Assert.Equal(watch.LastCheckedAt!.Value.UtcTicks / 10, restoredWatch!.LastCheckedAt!.Value.UtcTicks / 10);
            Assert.Single(await watchStore.GetEventsAsync(watch.Id));
        }
    }

    [PostgresFact]
    public async Task concurrent_workers_claim_distinct_jobs_and_heartbeats_are_fenced()
    {
        var connectionString = PostgresTestDatabase.ConnectionString;

        var options = new DbContextOptionsBuilder<PostgresContext>()
            .UseNpgsql(connectionString)
            .Options;
        var now = DateTimeOffset.UtcNow;
        var userId = $"integration-concurrency-{Guid.NewGuid():N}";
        var jobs = Enumerable.Range(0, 4)
            .Select(index => new NebulaAutonomyJob(
                Guid.NewGuid(),
                Guid.NewGuid(),
                userId,
                "/tmp/nebula-autonomy-concurrency",
                NebulaAutonomyJobStatus.Queued,
                50,
                0,
                null,
                null,
                null,
                now,
                $"concurrency:{userId}:{index}:{Guid.NewGuid():N}",
                null,
                null,
                NebulaBudget.ForProfile(AutonomyProfile.Standard),
                NebulaJobUsage.Empty,
                now,
                null,
                null))
            .ToList();

        await using (var setup = new PostgresContext(options))
        {
            await setup.Database.MigrateAsync();
            await setup.Database.ExecuteSqlRawAsync(
                "TRUNCATE TABLE nebula_watch_events, nebula_watch_subscriptions, nebula_autonomy_notifications, nebula_autonomy_settings, nebula_autonomy_jobs;");
            var store = new PostgresAutonomyJobStore(setup);
            foreach (var job in jobs)
            {
                await store.EnqueueAsync(job);
            }
        }

        await using var workerAContext = new PostgresContext(options);
        await using var workerBContext = new PostgresContext(options);
        var workerA = new PostgresAutonomyJobStore(workerAContext);
        var workerB = new PostgresAutonomyJobStore(workerBContext);
        var barrier = new Barrier(2);

        async Task<NebulaAutonomyJob?> ClaimAsync(
            PostgresAutonomyJobStore store,
            string workerId) =>
            await Task.Run(async () =>
            {
                barrier.SignalAndWait();
                return await store.ClaimNextAsync(userId, workerId, now, TimeSpan.FromMinutes(2));
            });

        var firstRound = await Task.WhenAll(
            ClaimAsync(workerA, "worker-a"),
            ClaimAsync(workerB, "worker-b"));
        var secondRound = await Task.WhenAll(
            ClaimAsync(workerA, "worker-a"),
            ClaimAsync(workerB, "worker-b"));

        var claimed = firstRound.Concat(secondRound).OfType<NebulaAutonomyJob>().ToList();
        Assert.Equal(4, claimed.Count);
        Assert.Equal(4, claimed.Select(job => job.Id).Distinct().Count());
        Assert.All(claimed, job => Assert.Equal(NebulaAutonomyJobStatus.Leased, job.Status));
        Assert.Contains(claimed, job => job.LeaseOwner == "worker-a");
        Assert.Contains(claimed, job => job.LeaseOwner == "worker-b");
        Assert.Null(await workerA.ClaimNextAsync(userId, "worker-a", now, TimeSpan.FromMinutes(2)));

        var jobOwnedByA = claimed.First(job => job.LeaseOwner == "worker-a");
        Assert.False(await workerB.HeartbeatAsync(
            jobOwnedByA.Id,
            "worker-b",
            now.AddSeconds(30),
            TimeSpan.FromMinutes(2)));
        Assert.True(await workerA.HeartbeatAsync(
            jobOwnedByA.Id,
            "worker-a",
            now.AddSeconds(30),
            TimeSpan.FromMinutes(2)));
        var expired = await workerB.RecoverExpiredLeasesAsync(userId, now.AddMinutes(3));
        Assert.Contains(expired, job => job.Id == jobOwnedByA.Id);
        Assert.False(await workerA.HeartbeatAsync(
            jobOwnedByA.Id, "worker-a", now.AddMinutes(4), TimeSpan.FromMinutes(2)));
        Assert.Null(await workerA.UpdateAsync(jobOwnedByA, "worker-a"));
        Assert.Null(await workerA.UpdateAsync(jobOwnedByA));
        Assert.Equal(NebulaAutonomyJobStatus.Abandoned, (await workerB.GetAsync(jobOwnedByA.Id))!.Status);
    }
}
