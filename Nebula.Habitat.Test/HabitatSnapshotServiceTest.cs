using Moq;
using Nebula.Core.Agent;
using Nebula.Core.Autonomy;
using Nebula.Core.Identity;
using Nebula.Habitat;

namespace Nebula.Habitat.Test;

public sealed class HabitatSnapshotServiceTest
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task snapshot_uses_fresh_presence_as_real_activity()
    {
        var presence = new NebulaPresenceRecord(
            NebulaPresenceScope.Create("default", "", "agent-runner"),
            new NebulaPresenceState(
                NebulaPresenceStatus.Working,
                "build",
                "conversation",
                Now,
                Now,
                "working",
                Now));

        var service = CreateService(
            presenceRecords: [presence],
            activeJobs: [],
            runs: []);
        var snapshot = await service.GetSnapshotAsync("default", string.Empty);

        Assert.Equal(HabitatAvatarState.Working, snapshot.Activity.AvatarState);
        Assert.Equal(HabitatPlace.Office, snapshot.Activity.Place);
        Assert.NotEmpty(snapshot.Scene.Places);
    }

    [Fact]
    public async Task global_presence_matches_a_workspace_scoped_habitat()
    {
        var presence = new NebulaPresenceRecord(
            NebulaPresenceScope.Create("default", string.Empty, "agent-runner"),
            new NebulaPresenceState(
                NebulaPresenceStatus.Working,
                "build",
                "conversation",
                Now,
                Now,
                "working",
                Now));

        var service = CreateService(
            presenceRecords: [presence],
            activeJobs: [],
            runs: []);
        var snapshot = await service.GetSnapshotAsync("default", "/projects/demo");

        Assert.Equal(HabitatAvatarState.Working, snapshot.Activity.AvatarState);
    }

    [Fact]
    public async Task stale_presence_renders_offline_not_working()
    {
        var stale = Now - TimeSpan.FromMinutes(30);
        var presence = new NebulaPresenceRecord(
            NebulaPresenceScope.Create("default", "", "agent-runner"),
            new NebulaPresenceState(
                NebulaPresenceStatus.Working,
                "build",
                "conversation",
                stale,
                stale,
                "working",
                stale));

        var service = CreateService(
            presenceRecords: [presence],
            activeJobs: [],
            runs: []);
        var snapshot = await service.GetSnapshotAsync("default", string.Empty);

        Assert.NotEqual(HabitatAvatarState.Working, snapshot.Activity.AvatarState);
        Assert.Equal(HabitatAvatarState.Offline, snapshot.Activity.AvatarState);
    }

    [Fact]
    public async Task active_job_is_used_when_no_presence_exists()
    {
        var objective = new NebulaObjective(
            Guid.NewGuid(),
            "Criar projeto",
            NebulaObjectiveOrigin.UserDelegated,
            NebulaObjectiveStatus.Running,
            "Sucesso",
            Now);
        var run = new AgentRun(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            "prompt",
            "model",
            "Running",
            Now,
            null,
            null,
            false,
            []);
        var job = new NebulaAutonomyJob(
            Guid.NewGuid(),
            objective.Id,
            "default",
            string.Empty,
            NebulaAutonomyJobStatus.Running,
            10,
            1,
            "worker",
            Now,
            Now,
            Now,
            "dedupe",
            run.Id,
            null,
            new NebulaBudget(),
            new NebulaJobUsage(0, 0, 0, 1, 1, 0),
            Now,
            Now,
            null);

        var service = CreateService(
            presenceRecords: [],
            activeJobs: [job],
            runs: [run],
            objective: objective);
        var snapshot = await service.GetSnapshotAsync("default", string.Empty);

        Assert.Equal(HabitatAvatarState.Working, snapshot.Activity.AvatarState);
        Assert.Equal("Criar projeto", snapshot.Activity.ObjectiveTitle);
        Assert.Equal(run.Id, snapshot.Activity.RunId);
    }

    [Fact]
    public async Task notifications_and_recent_runs_are_projected()
    {
        var notification = new NebulaAutonomyNotification(
            Guid.NewGuid(),
            "default",
            string.Empty,
            NebulaNotificationKind.Completed,
            NebulaNotificationSeverity.Success,
            "Concluido",
            "Objetivo concluido",
            "objective:1",
            null,
            null,
            null,
            Now,
            null);
        var run = new AgentRun(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            "prompt",
            "model",
            "Completed",
            Now,
            Now,
            "ok",
            false,
            []);

        var service = CreateService(
            presenceRecords: [],
            activeJobs: [],
            runs: [run],
            notifications: [notification]);
        var snapshot = await service.GetSnapshotAsync("default", string.Empty);

        Assert.Single(snapshot.Notifications);
        Assert.Single(snapshot.RecentRuns);
        Assert.Equal("Concluido", snapshot.Notifications[0].Title);
    }

    private static HabitatSnapshotService CreateService(
        IReadOnlyList<NebulaPresenceRecord> presenceRecords,
        IReadOnlyList<NebulaAutonomyJob> activeJobs,
        IReadOnlyList<AgentRun> runs,
        NebulaObjective? objective = null,
        IReadOnlyList<NebulaAutonomyNotification>? notifications = null)
    {
        var presenceStore = new Mock<INebulaPresenceStore>();
        presenceStore
            .Setup(store => store.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(presenceRecords);

        var jobStore = new Mock<IAutonomyJobStore>();
        jobStore
            .Setup(store => store.GetActiveAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(activeJobs);

        var runStore = new Mock<IAgentRunStore>();
        runStore
            .Setup(store => store.GetRunsAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(runs);
        runStore
            .Setup(store => store.GetRunAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) =>
                runs.FirstOrDefault(run => run.Id == id));

        var notificationStore = new Mock<IAutonomyNotificationStore>();
        notificationStore
            .Setup(store => store.GetRecentAsync(
                It.IsAny<string>(),
                It.IsAny<int>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(notifications ?? []);

        var objectiveStore = new Mock<INebulaObjectiveStore>();
        objectiveStore
            .Setup(store => store.GetAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(objective);

        return new HabitatSnapshotService(
            presenceStore.Object,
            jobStore.Object,
            runStore.Object,
            notificationStore.Object,
            objectiveStore.Object,
            new FixedTimeProvider(Now));
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
