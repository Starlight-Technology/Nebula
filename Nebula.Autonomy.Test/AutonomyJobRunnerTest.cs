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
    public async Task Recovery_releases_only_the_objective_still_running_the_expired_job()
    {
        foreach (var status in new[] { NebulaObjectiveStatus.Running, NebulaObjectiveStatus.Paused,
                     NebulaObjectiveStatus.Blocked, NebulaObjectiveStatus.NeedsReview })
        {
            foreach (var sameRun in new[] { true, false })
            {
                var context = await CreateContextAsync();
                await context.Jobs.UpdateAsync(context.Job with { Status = NebulaAutonomyJobStatus.Running });
                await context.Objectives.UpdateAsync(context.Objective with
                {
                    Status = status,
                    LastRunId = sameRun ? context.Job.RunId : Guid.NewGuid()
                });
                await context.Runner.RecoverExpiredLeasesAsync("operator", Now.AddMinutes(3), CancellationToken.None);
                Assert.Equal(NebulaAutonomyJobStatus.Abandoned, (await context.Jobs.GetAsync(context.Job.Id))!.Status);
                var expected = sameRun && status == NebulaObjectiveStatus.Running ? NebulaObjectiveStatus.Ready : status;
                Assert.Equal(expected, (await context.Objectives.GetAsync(context.Objective.Id))!.Status);
            }
        }
    }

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
        Assert.Equal(child.Id, objective.LastRunId);
    }

    [Fact]
    public async Task Pausing_an_objective_releases_the_waiting_job_without_a_child()
    {
        var context = await CreateContextAsync();
        await context.Objectives.UpdateAsync(context.Objective with { Status = NebulaObjectiveStatus.Paused });
        await context.Runner.ReconcileWaitingApprovalAsync(context.Settings);
        Assert.Equal(NebulaAutonomyJobStatus.Cancelled, (await context.Jobs.GetAsync(context.Job.Id))!.Status);
        Assert.Equal(NebulaObjectiveStatus.Paused, (await context.Objectives.GetAsync(context.Objective.Id))!.Status);
    }

    [Fact]
    public async Task An_older_continuation_does_not_complete_a_newer_objective_run()
    {
        var context = await CreateContextAsync();
        var newer = Guid.NewGuid();
        await context.Objectives.UpdateAsync(context.Objective with { LastRunId = newer });
        var parent = context.Job.RunId!.Value;
        var child = CreateRun(parent, "Completed", "Verified");
        context.RunStore.Setup(store => store.GetRunsByParentAsync(parent, It.IsAny<CancellationToken>()))
            .ReturnsAsync([child]);
        await context.Runner.ReconcileWaitingApprovalAsync(context.Settings);
        var objective = await context.Objectives.GetAsync(context.Objective.Id);
        Assert.Equal(newer, objective!.LastRunId);
        Assert.Equal(NebulaObjectiveStatus.Running, objective.Status);
        Assert.Equal(NebulaAutonomyJobStatus.Cancelled, (await context.Jobs.GetAsync(context.Job.Id))!.Status);
    }

    [Fact]
    public async Task Approved_continuation_can_finish_after_a_running_poll()
    {
        var context = await CreateContextAsync();
        var parent = context.Job.RunId!.Value;
        var child = CreateRun(parent, "Running");
        context.RunStore.Setup(store => store.GetRunsByParentAsync(parent, It.IsAny<CancellationToken>()))
            .ReturnsAsync([child]);
        await context.Runner.ReconcileWaitingApprovalAsync(context.Settings);
        Assert.Equal(child.Id, (await context.Jobs.GetAsync(context.Job.Id))!.RunId);
        Assert.Equal(child.Id, (await context.Objectives.GetAsync(context.Objective.Id))!.LastRunId);

        context.RunStore.Setup(store => store.GetRunAsync(child.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(child with { Status = "Completed", Response = "Verified.", FinishedAt = Now.AddMinutes(1) });
        await context.Runner.ReconcileWaitingApprovalAsync(context.Settings);
        Assert.Equal(NebulaAutonomyJobStatus.Completed, (await context.Jobs.GetAsync(context.Job.Id))!.Status);
        Assert.Equal(NebulaObjectiveStatus.Completed, (await context.Objectives.GetAsync(context.Objective.Id))!.Status);
    }

    [Fact]
    public async Task Approved_continuation_can_request_another_approval_after_a_running_poll()
    {
        var context = await CreateContextAsync();
        var parent = context.Job.RunId!.Value;
        var child = CreateRun(parent, "Running");
        context.RunStore.Setup(store => store.GetRunsByParentAsync(parent, It.IsAny<CancellationToken>()))
            .ReturnsAsync([child]);
        await context.Runner.ReconcileWaitingApprovalAsync(context.Settings);
        context.RunStore.Setup(store => store.GetRunAsync(child.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(child with { Status = "AwaitingApproval" });
        await context.Runner.ReconcileWaitingApprovalAsync(context.Settings);
        await context.Runner.ReconcileWaitingApprovalAsync(context.Settings);
        var notifications = await context.Notifications.GetRecentAsync("operator");
        Assert.Single(notifications, item => item.JobId == context.Job.Id);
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
            DateTimeOffset.UtcNow,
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

    [Theory]
    [InlineData("shutdown")]
    [InlineData("paused-shutdown")]
    [InlineData("paused")]
    [InlineData("cancelled")]
    [InlineData("lease-loss")]
    [InlineData("expired-before-start")]
    [InlineData("queue-timeout")]
    [InlineData("monitor-error")]
    [InlineData("tokens")]
    [InlineData("network")]
    public async Task Interrupted_run_cancels_execution_and_only_shutdown_requeues(string cause)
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
            DateTimeOffset.UtcNow,
            TimeSpan.FromMinutes(2)))!;
        job = job with { Budget = job.Budget with { MaxTokens = 10, MaxNetworkBytes = 100 } };
        if (cause == "queue-timeout")
        {
            job = job with { Budget = job.Budget with { MaxDurationSeconds = 1 } };
        }
        if (cause == "expired-before-start")
        {
            await jobs.RecoverExpiredLeasesAsync("operator", DateTimeOffset.UtcNow.AddDays(1));
        }
        var runId = Guid.NewGuid();
        CancellationToken execution = default;
        var orchestrator = new Mock<IAgentRunOrchestrator>();
        orchestrator
            .Setup(service => service.RunAsync(It.IsAny<AgentActionRunRequest>(), It.IsAny<CancellationToken>()))
            .Callback<AgentActionRunRequest, CancellationToken>((request, token) =>
            {
                execution = token;
                request.UsageCallback!(6, cause == "tokens" ? 5 : 4, cause == "network" ? 101 : 100);
            })
            .Returns<AgentActionRunRequest, CancellationToken>(async (_, token) =>
            {
                if (cause == "queue-timeout")
                {
                    await Task.Delay(TimeSpan.FromSeconds(10), token);
                }
                return runId;
            });
        var runs = new Mock<IAgentRunStore>();
        if (cause == "monitor-error")
        {
            runs.Setup(store => store.GetRunAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new IOException("Monitor unavailable"));
        }
        var runner = CreateRunner(
            orchestrator.Object,
            runs.Object,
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
        if (cause == "expired-before-start")
        {
            Assert.Equal(NebulaAutonomyJobStatus.Abandoned, (await running).Status);
            Assert.False(execution.CanBeCanceled);
            return;
        }
        if (cause == "queue-timeout")
        {
            var result = await running.WaitAsync(TimeSpan.FromSeconds(4));
            Assert.Equal(NebulaAutonomyJobStatus.Failed, result.Status);
            Assert.True(execution.IsCancellationRequested);
            Assert.Contains("duration budget", result.LastError);
            return;
        }
        Assert.Equal(NebulaAutonomyJobStatus.Running, (await jobs.GetAsync(job.Id))!.Status);
        if (cause is "paused-shutdown" or "paused" or "cancelled")
        {
            var requested = cause == "cancelled" ? NebulaObjectiveStatus.Cancelled : NebulaObjectiveStatus.Paused;
            await objectiveService.ChangeStatusAsync(objective.Id, requested);
            if (cause == "paused-shutdown")
            {
                cancellation.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
            }
            else
            {
                await running.WaitAsync(TimeSpan.FromSeconds(5));
            }

            Assert.True(execution.IsCancellationRequested);
            Assert.Equal(requested, (await objectives.GetAsync(objective.Id))!.Status);
            Assert.Equal(NebulaAutonomyJobStatus.Cancelled, (await jobs.GetAsync(job.Id))!.Status);
            return;
        }

        if (cause == "lease-loss")
        {
            Assert.Single(await jobs.RecoverExpiredLeasesAsync("operator", DateTimeOffset.UtcNow.AddDays(1)));
            var result = await running.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(NebulaAutonomyJobStatus.Abandoned, result.Status);
            Assert.True(execution.IsCancellationRequested);
            Assert.Equal(NebulaObjectiveStatus.Running, (await objectives.GetAsync(objective.Id))!.Status);
            return;
        }

        if (cause is "monitor-error" or "tokens" or "network")
        {
            var failed = await running.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(NebulaAutonomyJobStatus.Failed, failed.Status);
            Assert.Equal(runId, failed.RunId);
            Assert.Equal(NebulaObjectiveStatus.Failed, (await objectives.GetAsync(objective.Id))!.Status);
            if (cause == "tokens")
            {
                Assert.Equal(11, failed.Usage.TotalTokens);
                Assert.Contains("token budget", failed.LastError);
            }
            else if (cause == "network")
            {
                Assert.Equal(101, failed.Usage.NetworkBytes);
                Assert.Contains("network budget", failed.LastError);
            }
            else
            {
                Assert.DoesNotContain("Monitor unavailable", failed.LastError);
            }

            Assert.True(execution.IsCancellationRequested);
            return;
        }

        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        Assert.True(execution.IsCancellationRequested);
        var storedJob = await jobs.GetAsync(job.Id);
        var storedObjective = await objectives.GetAsync(objective.Id);
        Assert.Equal(NebulaAutonomyJobStatus.Queued, storedJob!.Status);
        Assert.Equal(NebulaObjectiveStatus.Ready, storedObjective!.Status);
    }

    [Fact]
    public void Polling_interval_cannot_outlast_the_heartbeat_interval()
    {
        var options = new AutonomyOptions { RunPollIntervalSeconds = 600, LeaseDurationSeconds = 30 };
        Assert.Equal(TimeSpan.FromSeconds(15), options.RunPollInterval);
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
