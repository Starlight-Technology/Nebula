using Microsoft.Extensions.Logging.Abstractions;

using Moq;

using Nebula.Agent;
using Nebula.Agent.Application;
using Nebula.Agent.Data;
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

    [Fact]
    public async Task Run_persists_prompt_request_before_starting_the_run()
    {
        var objectives = new InMemoryNebulaObjectiveStore();
        var objectiveService = new NebulaObjectiveService(objectives);
        var objective = await objectiveService.CreateIfAbsentAsync(new NebulaObjective(
            Guid.NewGuid(),
            "List the workspace files",
            NebulaObjectiveOrigin.UserDelegated,
            NebulaObjectiveStatus.Ready,
            "The files are listed.",
            Now,
            ApprovedAt: Now,
            ApprovedBy: "operator",
            UserId: "operator"));
        var jobs = new InMemoryAutonomyJobStore();
        await jobs.EnqueueAsync(new NebulaAutonomyJob(
            Guid.NewGuid(),
            objective.Id,
            "operator",
            "/tmp/nebula-autonomy-test",
            NebulaAutonomyJobStatus.Queued,
            50,
            0,
            null,
            null,
            null,
            Now,
            $"objective:{objective.Id:N}:v{objective.Version:N}",
            null,
            null,
            NebulaBudget.ForProfile(AutonomyProfile.Standard),
            NebulaJobUsage.Empty,
            Now,
            null,
            null));
        var job = (await jobs.ClaimNextAsync(
            "operator",
            "worker-a",
            Now,
            TimeSpan.FromMinutes(2)))!;

        var runId = Guid.NewGuid();
        var notifications = new InMemoryAutonomyNotificationStore();
        var runStore = new Mock<IAgentRunStore>();
        runStore
            .Setup(store => store.GetRunAsync(runId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateRun(runId, objective.Id, "Completed", "Files listed."));
        AgentActionRunRequest? startedRequest = null;
        var orchestrator = new Mock<IAgentRunOrchestrator>();
        orchestrator
            .Setup(service => service.RunAsync(It.IsAny<AgentActionRunRequest>(), It.IsAny<CancellationToken>()))
            .Callback<AgentActionRunRequest, CancellationToken>((request, _) => startedRequest = request)
            .ReturnsAsync(runId);
        PromptRequest? savedPrompt = null;
        var promptRepository = new Mock<IPromptRequestRepository>();
        promptRepository
            .Setup(repository => repository.SaveAsync(It.IsAny<PromptRequest>(), It.IsAny<CancellationToken>()))
            .Callback<PromptRequest, CancellationToken>((request, _) => savedPrompt = request)
            .ReturnsAsync((PromptRequest request, CancellationToken _) => request);
        var runner = CreateRunner(
            orchestrator.Object,
            runStore.Object,
            jobs,
            objectives,
            notifications,
            promptRepository.Object);
        var settings = NebulaAutonomySettings.CreateDefault(
            "operator",
            "/tmp/nebula-autonomy-test",
            AutonomyProfile.Standard,
            Now);

        var completed = await runner.RunAsync(job, settings, CancellationToken.None);

        Assert.NotNull(savedPrompt);
        Assert.NotNull(startedRequest);
        var storedJob = await jobs.GetAsync(job.Id);
        var storedObjective = await objectives.GetAsync(objective.Id);
        Assert.Equal(NebulaAutonomyJobStatus.Completed, storedJob!.Status);
        Assert.Equal(NebulaObjectiveStatus.Completed, storedObjective!.Status);
        Assert.Equal(NebulaAutonomyJobStatus.Completed, completed.Status);
        Assert.Equal(savedPrompt!.Id, startedRequest!.RequestId);
    }

    [Fact]
    public async Task Cancellation_requeues_the_job_and_resets_the_objective()
    {
        var objectives = new InMemoryNebulaObjectiveStore();
        var objectiveService = new NebulaObjectiveService(objectives);
        var objective = await objectiveService.CreateIfAbsentAsync(new NebulaObjective(
            Guid.NewGuid(),
            "List the workspace files",
            NebulaObjectiveOrigin.UserDelegated,
            NebulaObjectiveStatus.Ready,
            "The files are listed.",
            Now,
            ApprovedAt: Now,
            ApprovedBy: "operator",
            UserId: "operator"));
        var jobs = new InMemoryAutonomyJobStore();
        await jobs.EnqueueAsync(new NebulaAutonomyJob(
            Guid.NewGuid(),
            objective.Id,
            "operator",
            "/tmp/nebula-autonomy-test",
            NebulaAutonomyJobStatus.Queued,
            50,
            0,
            null,
            null,
            null,
            Now,
            $"objective:{objective.Id:N}:v{objective.Version:N}",
            null,
            null,
            NebulaBudget.ForProfile(AutonomyProfile.Standard),
            NebulaJobUsage.Empty,
            Now,
            null,
            null));
        var job = (await jobs.ClaimNextAsync(
            "operator",
            "worker-a",
            Now,
            TimeSpan.FromMinutes(2)))!;
        var orchestrator = new Mock<IAgentRunOrchestrator>();
        orchestrator
            .Setup(service => service.RunAsync(It.IsAny<AgentActionRunRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Guid.NewGuid());
        var runner = CreateRunner(
            orchestrator.Object,
            Mock.Of<IAgentRunStore>(),
            jobs,
            objectives,
            new InMemoryAutonomyNotificationStore());
        var settings = NebulaAutonomySettings.CreateDefault(
            "operator",
            "/tmp/nebula-autonomy-test",
            AutonomyProfile.Standard,
            Now);
        using var cancellation = new CancellationTokenSource();

        var running = runner.RunAsync(job, settings, cancellation.Token);
        await Task.Delay(100);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        var storedJob = await jobs.GetAsync(job.Id);
        var storedObjective = await objectives.GetAsync(objective.Id);
        Assert.Equal(NebulaAutonomyJobStatus.Queued, storedJob!.Status);
        Assert.Equal(NebulaObjectiveStatus.Ready, storedObjective!.Status);
    }

    private static AutonomyJobRunner CreateRunner(
        IAgentRunOrchestrator orchestrator,
        IAgentRunStore runStore,
        InMemoryAutonomyJobStore jobs,
        InMemoryNebulaObjectiveStore objectives,
        InMemoryAutonomyNotificationStore notifications,
        IPromptRequestRepository? promptRepository = null) =>
        new(
            orchestrator,
            runStore,
            jobs,
            objectives,
            notifications,
            new NebulaIdentityService(new InMemoryNebulaStateStore()),
            new AutonomySupervisor(),
            new NebulaRuntimeSettings { MainModel = "test", UserId = "operator" },
            new AutonomyOptions
            {
                UserId = "operator",
                WorkerId = "worker-a",
                RunPollIntervalSeconds = 1
            },
            NullLogger<AutonomyJobRunner>.Instance,
            telemetrySource: null,
            promptRepository: promptRepository);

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
        CreateRun(Guid.NewGuid(), Guid.NewGuid(), status, response, parentRunId);

    private static AgentRun CreateRun(
        Guid runId,
        Guid conversationId,
        string status,
        string? response = null,
        Guid? parentRunId = null) =>
        new(
            runId,
            conversationId,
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
