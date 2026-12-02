using Microsoft.Extensions.Logging.Abstractions;

using Moq;

using Nebula.Agent.Application;
using Nebula.Core.Agent;
using Nebula.Core.Autonomy;
using Nebula.Core.Configuration;
using Nebula.Core.Identity;
using Nebula.Services.Autonomy;
using Nebula.Services.Identity;

namespace Nebula.Autonomy.Test;

public sealed class AutonomyJobRunnerTest
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Waiting_approval_job_completes_when_approved_continuation_finishes()
    {
        var context = await CreateContextAsync();
        var parentRunId = context.Job.RunId!.Value;
        var child = CreateRun(parentRunId, "Completed", response: "Approved command executed.");
        context.RunStore
            .Setup(store => store.GetRunsByParentAsync(parentRunId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([child]);

        await context.Runner.ReconcileWaitingApprovalAsync(context.Settings);

        var job = await context.Jobs.GetAsync(context.Job.Id);
        var objective = await context.Objectives.GetAsync(context.Objective.Id);

        Assert.NotNull(job);
        Assert.Equal(NebulaAutonomyJobStatus.Completed, job!.Status);
        Assert.Equal(child.Id, job.RunId);
        Assert.Equal(NebulaObjectiveStatus.Completed, objective!.Status);
    }

    [Fact]
    public async Task Second_approval_links_the_latest_run_without_duplicate_notification()
    {
        var context = await CreateContextAsync();
        var parentRunId = context.Job.RunId!.Value;
        var child = CreateRun(parentRunId, "AwaitingApproval");
        context.RunStore
            .Setup(store => store.GetRunsByParentAsync(parentRunId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([child]);

        await context.Runner.ReconcileWaitingApprovalAsync(context.Settings);
        await context.Runner.ReconcileWaitingApprovalAsync(context.Settings);

        var job = await context.Jobs.GetAsync(context.Job.Id);
        var notifications = await context.Notifications.GetRecentAsync("operator");

        Assert.NotNull(job);
        Assert.Equal(NebulaAutonomyJobStatus.WaitingApproval, job!.Status);
        Assert.Equal(child.Id, job.RunId);
        Assert.Single(notifications, item => item.JobId == job.Id);
    }

    private static async Task<TestContext> CreateContextAsync()
    {
        var objectives = new InMemoryNebulaObjectiveStore();
        var objectiveService = new NebulaObjectiveService(objectives);
        var objective = await objectiveService.CreateIfAbsentAsync(new NebulaObjective(
            Guid.NewGuid(),
            "Validate the approved change",
            NebulaObjectiveOrigin.UserDelegated,
            NebulaObjectiveStatus.Running,
            "The approved change is verified.",
            Now,
            ApprovedAt: Now,
            ApprovedBy: "operator",
            UserId: "operator"));
        var jobs = new InMemoryAutonomyJobStore();
        var job = new NebulaAutonomyJob(
            Guid.NewGuid(),
            objective.Id,
            "operator",
            "/tmp/nebula-autonomy-test",
            NebulaAutonomyJobStatus.WaitingApproval,
            50,
            0,
            "worker-a",
            Now.AddMinutes(2),
            Now,
            Now,
            $"objective:{objective.Id:N}:v{objective.Version:N}",
            Guid.NewGuid(),
            "Waiting for approval.",
            NebulaBudget.ForProfile(AutonomyProfile.Standard),
            NebulaJobUsage.Empty,
            Now,
            Now,
            null);
        job = await jobs.EnqueueAsync(job);

        var notifications = new InMemoryAutonomyNotificationStore();
        var runStore = new Mock<IAgentRunStore>();
        var runner = new AutonomyJobRunner(
            Mock.Of<IAgentRunOrchestrator>(),
            runStore.Object,
            jobs,
            objectives,
            notifications,
            new NebulaIdentityService(new InMemoryNebulaStateStore()),
            new AutonomySupervisor(),
            new NebulaRuntimeSettings { MainModel = "test", UserId = "operator" },
            new AutonomyOptions { UserId = "operator" },
            NullLogger<AutonomyJobRunner>.Instance,
            telemetrySource: null);
        var settings = NebulaAutonomySettings.CreateDefault(
            "operator",
            string.Empty,
            AutonomyProfile.Standard,
            Now);

        return new TestContext(runner, jobs, objectives, notifications, runStore, settings, objective, job);
    }

    private static AgentRun CreateRun(Guid parentRunId, string status, string? response = null) =>
        new(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Approved continuation",
            "test",
            status,
            Now,
            status == "Completed" ? Now.AddMinutes(1) : null,
            response,
            false,
            [],
            Artifacts: [],
            Approvals: [],
            ParentRunId: parentRunId);

    private sealed record TestContext(
        AutonomyJobRunner Runner,
        InMemoryAutonomyJobStore Jobs,
        InMemoryNebulaObjectiveStore Objectives,
        InMemoryAutonomyNotificationStore Notifications,
        Mock<IAgentRunStore> RunStore,
        NebulaAutonomySettings Settings,
        NebulaObjective Objective,
        NebulaAutonomyJob Job);
}
