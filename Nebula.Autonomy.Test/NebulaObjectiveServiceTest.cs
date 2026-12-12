using Nebula.Core.Autonomy;
using Nebula.Core.Identity;
using Nebula.Services.Identity;

namespace Nebula.Autonomy.Test;

public sealed class NebulaObjectiveServiceTest
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Approving_system_suggestion_makes_it_ready()
    {
        var store = new InMemoryNebulaObjectiveStore();
        var service = new NebulaObjectiveService(store);
        var objective = await service.CreateIfAbsentAsync(CreateSuggestion());

        var approved = await service.ApproveSuggestionAsync(objective.Id, "operator");

        Assert.Equal(NebulaObjectiveStatus.Ready, approved.Status);
        Assert.Equal("operator", approved.ApprovedBy);
        Assert.NotNull(approved.ApprovedAt);
    }

    [Fact]
    public async Task System_suggestion_cannot_be_ready_without_approval()
    {
        var invalid = CreateSuggestion() with { Status = NebulaObjectiveStatus.Ready };

        Assert.False(invalid.IsValid(out var error));
        Assert.Contains("explicit operator approval", error);
    }

    [Fact]
    public async Task Approved_system_suggestion_can_enter_running_state()
    {
        var store = new InMemoryNebulaObjectiveStore();
        var service = new NebulaObjectiveService(store);
        var objective = await service.CreateIfAbsentAsync(CreateSuggestion());
        var approved = await service.ApproveSuggestionAsync(objective.Id, "operator");

        var running = await service.UpdateAsync(
            approved with { Status = NebulaObjectiveStatus.Running });

        Assert.Equal(NebulaObjectiveStatus.Running, running.Status);
        Assert.NotNull(running.ApprovedAt);
    }

    [Fact]
    public async Task Dependencies_must_exist_and_be_completed_to_run()
    {
        var store = new InMemoryNebulaObjectiveStore();
        var service = new NebulaObjectiveService(store);
        var dependency = await service.CreateIfAbsentAsync(
            CreateUserObjective() with { Status = NebulaObjectiveStatus.Ready });
        var objective = await service.CreateIfAbsentAsync(
            CreateUserObjective() with { DependsOn = [dependency.Id] });

        Assert.False(await service.CanRunAsync(objective, Now));

        dependency = (await service.ChangeStatusAsync(dependency.Id, NebulaObjectiveStatus.Completed))!;
        var refreshed = (await service.GetAsync(objective.Id))!;

        Assert.True(await service.CanRunAsync(refreshed, Now));
        Assert.Equal(NebulaObjectiveStatus.Completed, dependency.Status);
    }

    [Fact]
    public async Task Missing_dependency_is_rejected()
    {
        var service = new NebulaObjectiveService(new InMemoryNebulaObjectiveStore());

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.CreateIfAbsentAsync(
                CreateUserObjective() with { DependsOn = [Guid.NewGuid()] }));
    }

    [Fact]
    public async Task Dependency_cycle_is_rejected()
    {
        var store = new InMemoryNebulaObjectiveStore();
        var service = new NebulaObjectiveService(store);
        var first = await service.CreateIfAbsentAsync(CreateUserObjective());
        var second = await service.CreateIfAbsentAsync(
            CreateUserObjective() with { DependsOn = [first.Id] });

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.UpdateAsync(first with { DependsOn = [second.Id] }));
    }

    [Fact]
    public async Task Update_uses_optimistic_version()
    {
        var store = new InMemoryNebulaObjectiveStore();
        var service = new NebulaObjectiveService(store);
        var objective = await service.CreateIfAbsentAsync(CreateUserObjective());

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.UpdateAsync(objective with
            {
                Status = NebulaObjectiveStatus.Paused,
                Version = Guid.NewGuid()
            }));
    }

    [Fact]
    public async Task Waiting_time_ages_low_priority_objectives_ahead_of_new_high_priority_work()
    {
        var service = new NebulaObjectiveService(new InMemoryNebulaObjectiveStore());
        var oldLowPriority = await service.CreateIfAbsentAsync(
            CreateUserObjective() with
            {
                Priority = 0,
                CreatedAt = Now.AddHours(-60)
            });
        var newHighPriority = await service.CreateIfAbsentAsync(
            CreateUserObjective() with
            {
                Priority = 100,
                CreatedAt = Now
            });

        var runnable = await service.GetRunnableAsync("user", Now);

        Assert.Equal(oldLowPriority.Id, runnable[0].Id);
        Assert.Equal(newHighPriority.Id, runnable[1].Id);
        Assert.True(oldLowPriority.GetSchedulingPriority(Now)
            > newHighPriority.GetSchedulingPriority(Now));
    }

    private static NebulaObjective CreateUserObjective() => new(
        Guid.NewGuid(),
        "Build the project",
        NebulaObjectiveOrigin.UserDelegated,
        NebulaObjectiveStatus.Ready,
        "dotnet build succeeds",
        Now,
        UserId: "user");

    private static NebulaObjective CreateSuggestion() => new(
        Guid.NewGuid(),
        "Investigate a flaky test",
        NebulaObjectiveOrigin.SystemSuggestion,
        NebulaObjectiveStatus.Proposed,
        "Identify the root cause with evidence",
        Now,
        UserId: "user");
}
