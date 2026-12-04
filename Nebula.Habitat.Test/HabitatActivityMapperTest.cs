using Nebula.Core.Agent;
using Nebula.Core.Autonomy;
using Nebula.Core.Identity;
using Nebula.Habitat;

namespace Nebula.Habitat.Test;

public sealed class HabitatActivityMapperTest
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void working_presence_maps_to_office()
    {
        var presence = Presence(NebulaPresenceStatus.Working, "build");

        var activity = HabitatActivityMapper.Map(
            new HabitatActivityInput(presence, null, null, null, Now));

        Assert.Equal(HabitatAvatarState.Working, activity.AvatarState);
        Assert.Equal(HabitatPlace.Office, activity.Place);
        Assert.False(activity.IsStale);
    }

    [Fact]
    public void researching_presence_maps_to_library()
    {
        var presence = Presence(NebulaPresenceStatus.Researching, "docs");

        var activity = HabitatActivityMapper.Map(
            new HabitatActivityInput(presence, null, null, null, Now));

        Assert.Equal(HabitatAvatarState.Researching, activity.AvatarState);
        Assert.Equal(HabitatPlace.Library, activity.Place);
    }

    [Fact]
    public void stale_presence_is_offline_and_never_working()
    {
        var staleAt = Now - TimeSpan.FromMinutes(10);
        var presence = new NebulaEffectivePresence(
            NebulaPresenceScope.Create("default", "", "worker"),
            new NebulaPresenceState(
                NebulaPresenceStatus.Working,
                "build",
                "run",
                staleAt,
                staleAt,
                "running",
                staleAt),
            IsStale: true);

        var activity = HabitatActivityMapper.Map(
            new HabitatActivityInput(presence, null, null, null, Now));

        Assert.Equal(HabitatAvatarState.Offline, activity.AvatarState);
        Assert.Equal(HabitatPlace.Offline, activity.Place);
        Assert.NotEqual(HabitatAvatarState.Working, activity.AvatarState);
    }

    [Fact]
    public void no_signals_is_offline_not_working()
    {
        var activity = HabitatActivityMapper.Map(
            new HabitatActivityInput(null, null, null, null, Now));

        Assert.Equal(HabitatAvatarState.Offline, activity.AvatarState);
        Assert.True(activity.IsStale);
    }

    [Fact]
    public void active_job_derives_working_without_presence()
    {
        var job = Job(NebulaAutonomyJobStatus.Running);
        var objective = Objective();
        var run = Run("Running");

        var activity = HabitatActivityMapper.Map(
            new HabitatActivityInput(null, job, objective, run, Now));

        Assert.Equal(HabitatAvatarState.Working, activity.AvatarState);
        Assert.Equal(HabitatPlace.Office, activity.Place);
        Assert.Equal(objective.Title, activity.ObjectiveTitle);
        Assert.Equal(HabitatActivitySource.AutonomyJob, activity.Source);
    }

    [Fact]
    public void waiting_approval_job_maps_to_lounge()
    {
        var job = Job(NebulaAutonomyJobStatus.WaitingApproval);

        var activity = HabitatActivityMapper.Map(
            new HabitatActivityInput(null, job, Objective(), null, Now));

        Assert.Equal(HabitatAvatarState.Waiting, activity.AvatarState);
        Assert.Equal(HabitatPlace.Lounge, activity.Place);
    }

    [Fact]
    public void resting_presence_maps_to_rest_area()
    {
        var presence = Presence(NebulaPresenceStatus.Resting, null);

        var activity = HabitatActivityMapper.Map(
            new HabitatActivityInput(presence, null, null, null, Now));

        Assert.Equal(HabitatAvatarState.Resting, activity.AvatarState);
        Assert.Equal(HabitatPlace.RestArea, activity.Place);
    }

    private static NebulaEffectivePresence Presence(NebulaPresenceStatus status, string? activity)
    {
        var scope = NebulaPresenceScope.Create("default", "", "worker");
        return new NebulaEffectivePresence(
            scope,
            new NebulaPresenceState(status, activity, "run", Now, Now, "reason", Now),
            IsStale: false);
    }

    private static NebulaAutonomyJob Job(NebulaAutonomyJobStatus status) =>
        new(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "default",
            string.Empty,
            status,
            10,
            1,
            "worker",
            Now,
            Now,
            Now,
            "dedupe",
            Guid.NewGuid(),
            null,
            new NebulaBudget(),
            new NebulaJobUsage(0, 0, 0, 0, 1, 0),
            Now,
            Now,
            null);

    private static NebulaObjective Objective() =>
        new(
            Guid.NewGuid(),
            "Objetivo de teste",
            NebulaObjectiveOrigin.UserDelegated,
            NebulaObjectiveStatus.Running,
            "Sucesso",
            Now,
            null)
        {
            Priority = 10
        };

    private static AgentRun Run(string status) =>
        new(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            "prompt",
            "model",
            status,
            Now,
            null,
            null,
            false,
            []);
}
