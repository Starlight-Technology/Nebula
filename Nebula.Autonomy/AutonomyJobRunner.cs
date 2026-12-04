using Microsoft.Extensions.Logging;
using Nebula.Agent;
using Nebula.Agent.Application;
using Nebula.Agent.Data;
using Nebula.Core.Agent;
using Nebula.Core.Autonomy;
using Nebula.Core.Configuration;
using Nebula.Core.Identity;
using Nebula.Llama.Client.Telemetry;
using Nebula.Services.Identity;

namespace Nebula.Autonomy;

public sealed class AutonomyJobRunner(
    IAgentRunOrchestrator orchestrator,
    IAgentRunStore runStore,
    IAutonomyJobStore jobStore,
    INebulaObjectiveStore objectiveStore,
    IAutonomyNotificationStore notificationStore,
    NebulaIdentityService identityService,
    IAutonomySupervisor supervisor,
    NebulaRuntimeSettings runtimeSettings,
    AutonomyOptions options,
    ILogger<AutonomyJobRunner> logger,
    ITelemetrySource? telemetrySource = null,
    IPromptRequestRepository? promptRepository = null,
    NebulaPresenceService? presenceService = null)
{
    private static readonly HashSet<string> TerminalRunStatuses = new(StringComparer.Ordinal)
    {
        "Completed",
        "Failed",
        "Unsafe",
        "Blocked",
        "Cancelled",
        "AwaitingApproval"
    };

    public async Task<NebulaAutonomyJob> RunAsync(
        NebulaAutonomyJob job,
        NebulaAutonomySettings settings,
        CancellationToken cancellationToken)
    {
        var objective = await objectiveStore.GetAsync(job.ObjectiveId, cancellationToken);
        if (objective is null)
        {
            return await FailJobAsync(job, "The objective no longer exists.", cancellationToken);
        }

        var preVerdict = supervisor.EvaluatePre(objective, settings, DateTimeOffset.UtcNow);
        if (preVerdict.Decision != NebulaSupervisorDecision.Approve)
        {
            logger.LogInformation(
                "Autonomy job {JobId} stopped before execution: {Decision} {Reason}",
                job.Id,
                preVerdict.Decision,
                preVerdict.Reason);
            return await ApplyPreVerdictAsync(job, objective, settings, preVerdict, cancellationToken);
        }

        var resourceVerdict = supervisor.EvaluateResources(
            job.Budget,
            telemetrySource is null ? null : await telemetrySource.GetSnapshotAsync(cancellationToken));
        if (resourceVerdict.Decision != NebulaSupervisorDecision.Approve)
        {
            return await RequeueJobAsync(job, objective, settings, resourceVerdict.Reason, cancellationToken);
        }

        var now = DateTimeOffset.UtcNow;
        var conversationId = objective.ConversationId ?? objective.Id;
        var requestId = Guid.NewGuid();
        if (promptRepository is not null)
        {
            try
            {
                await promptRepository.SaveAsync(
                    new PromptRequest
                    {
                        Id = requestId,
                        Prompt = AutonomyPromptBuilder.Build(objective, job),
                        Mode = Nebula.Core.Interactions.InteractionMode.Agent,
                        Classification = Nebula.Core.Interactions.InteractionMode.Agent.ToString()
                    },
                    cancellationToken);
            }
            catch (Exception exception)
            {
                logger.LogWarning(
                    exception,
                    "Autonomy job {JobId} could not persist its prompt request",
                    job.Id);
                return await RequeueOrFailAsync(
                    job,
                    objective,
                    settings,
                    $"The prompt request could not be persisted: {exception.Message}",
                    cancellationToken);
            }
        }

        long promptTokens = 0;
        long completionTokens = 0;
        long networkBytes = 0;
        var request = new AgentActionRunRequest
        {
            ConversationId = conversationId,
            RequestId = requestId,
            Prompt = AutonomyPromptBuilder.Build(objective, job),
            Mode = Nebula.Core.Interactions.InteractionMode.Agent,
            ModelName = options.ModelName
                ?? runtimeSettings.MainModel
                ?? string.Empty,
            MaxSteps = job.Budget.MaxSteps > 0 ? job.Budget.MaxSteps : options.MaxStepsPerRun,
            MaxRetriesPerStep = options.MaxRetriesPerStep,
            WorkspaceRoot = string.IsNullOrWhiteSpace(objective.WorkspaceRoot)
                ? (string.IsNullOrWhiteSpace(settings.Workspace) ? null : settings.Workspace)
                : objective.WorkspaceRoot,
            UserId = settings.UserId,
            ObjectiveId = objective.Id,
            AutonomyJobId = job.Id,
            ProviderMode = runtimeSettings.ProviderMode,
            UsageCallback = (prompt, completion, bytes) =>
            {
                Interlocked.Add(ref promptTokens, prompt);
                Interlocked.Add(ref completionTokens, completion);
                Interlocked.Add(ref networkBytes, bytes);
            }
        };

        using var runCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Guid runId;
        try
        {
            runId = await orchestrator.RunAsync(request, runCancellation.Token);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Autonomy job {JobId} could not start a run", job.Id);
            return await RequeueOrFailAsync(job, objective, settings, exception.Message, cancellationToken);
        }

        job = job with
        {
            RunId = runId,
            Status = NebulaAutonomyJobStatus.Running,
            HeartbeatAt = now,
            LeaseExpiresAt = now + options.LeaseDuration,
            StartedAt = job.StartedAt ?? now
        };
        job = await jobStore.UpdateAsync(job, options.WorkerId, cancellationToken) ?? job;
        objective = (await objectiveStore.GetAsync(objective.Id, cancellationToken) ?? objective) with
        {
            Status = NebulaObjectiveStatus.Running,
            LastRunId = runId,
            AttemptCount = objective.AttemptCount + 1
        };
        objective = await objectiveStore.UpdateAsync(objective, cancellationToken) ?? objective;
        await SavePresenceAsync(
            NebulaPresenceStatus.Working,
            objective.Title,
            $"job:{job.Id:D}",
            "An autonomy objective is being worked on.",
            cancellationToken);

        var startedAt = now;
        AgentRun? run = null;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(options.RunPollInterval, cancellationToken);
                var observedAt = DateTimeOffset.UtcNow;
                run = await runStore.GetRunAsync(runId, cancellationToken);
                var usage = run is null
                    ? job.Usage with
                    {
                        ElapsedMilliseconds = (long)(observedAt - startedAt).TotalMilliseconds
                    }
                    : new NebulaJobUsage(
                        Interlocked.Read(ref promptTokens),
                        Interlocked.Read(ref completionTokens),
                        Interlocked.Read(ref networkBytes),
                        run.Steps.Count,
                        run.Steps.Count,
                        (long)(observedAt - startedAt).TotalMilliseconds);

                await jobStore.HeartbeatAsync(
                    job.Id,
                    options.WorkerId,
                    observedAt,
                    options.LeaseDuration,
                    usage,
                    cancellationToken);
                if (presenceService is not null)
                {
                    await presenceService.HeartbeatAsync(
                        AutonomyPresenceScope,
                        observedAt,
                        cancellationToken);
                }
                job = job with
                {
                    HeartbeatAt = observedAt,
                    LeaseExpiresAt = observedAt + options.LeaseDuration,
                    Usage = usage
                };

                if (IsBudgetExceeded(job, run, observedAt - startedAt, out var budgetReason))
                {
                    runCancellation.Cancel();
                    return await FailJobAsync(job, budgetReason, cancellationToken);
                }

                if (run is not null && TerminalRunStatuses.Contains(run.Status))
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            runCancellation.Cancel();
            job = job with
            {
                Status = NebulaAutonomyJobStatus.Queued,
                LeaseOwner = null,
                LeaseExpiresAt = null,
                AvailableAt = DateTimeOffset.UtcNow
            };
            await jobStore.UpdateAsync(job, options.WorkerId, CancellationToken.None);
            objective = (await objectiveStore.GetAsync(objective.Id, CancellationToken.None) ?? objective) with
            {
                Status = NebulaObjectiveStatus.Ready
            };
            await objectiveStore.UpdateAsync(objective, CancellationToken.None);
            throw;
        }

        if (run is null)
        {
            return await RequeueOrFailAsync(
                job,
                objective,
                settings,
                "The agent run record was not found.",
                cancellationToken);
        }

        var current = await jobStore.GetAsync(job.Id, cancellationToken);
        if (current?.Status == NebulaAutonomyJobStatus.Cancelled)
        {
            return current;
        }

        var verdict = supervisor.EvaluatePost(objective, job, run, settings);
        logger.LogInformation(
            "Autonomy job {JobId} run {RunId} ended with {Status}: {Decision} {Reason}",
            job.Id,
            runId,
            run.Status,
            verdict.Decision,
            verdict.Reason);

        return verdict.Decision switch
        {
            NebulaSupervisorDecision.Approve => await CompleteJobAsync(job, objective, run, cancellationToken),
            NebulaSupervisorDecision.PauseForApproval => await PauseForApprovalAsync(
                job,
                objective,
                run,
                verdict.Reason,
                cancellationToken),
            NebulaSupervisorDecision.Retry => await RequeueOrFailAsync(
                job,
                objective,
                settings,
                verdict.Reason,
                cancellationToken),
            _ => await FailJobAsync(job with { RunId = runId, LastError = verdict.Reason }, verdict.Reason, cancellationToken)
        };
    }

    public async Task ReconcileWaitingApprovalAsync(
        NebulaAutonomySettings settings,
        CancellationToken cancellationToken = default)
    {
        var waiting = await jobStore.GetByStatusAsync(
            settings.UserId,
            NebulaAutonomyJobStatus.WaitingApproval,
            limit: 50,
            cancellationToken);
        foreach (var job in waiting)
        {
            if (job.RunId is not { } parentRunId)
            {
                continue;
            }

            var children = await runStore.GetRunsByParentAsync(parentRunId, cancellationToken)
                ?? [];
            var child = children
                .OrderByDescending(run => run.StartedAt)
                .FirstOrDefault();
            if (child is null)
            {
                continue;
            }

            var objective = await objectiveStore.GetAsync(job.ObjectiveId, cancellationToken);
            if (objective is null)
            {
                continue;
            }

            var linkedJob = job with { RunId = child.Id };
            if (child.Status == "AwaitingApproval")
            {
                if (job.RunId == child.Id)
                {
                    continue;
                }

                await PauseForApprovalAsync(
                    linkedJob,
                    objective,
                    child,
                    "The approved continuation is waiting for another approval.",
                    cancellationToken,
                    allowLeaseTakeover: true);
                continue;
            }

            if (!TerminalRunStatuses.Contains(child.Status))
            {
                if (job.RunId != child.Id)
                {
                    await jobStore.UpdateAsync(
                        linkedJob with { LastError = $"Approved continuation is {child.Status}." },
                        expectedLeaseOwner: null,
                        cancellationToken);
                }

                continue;
            }

            var verdict = supervisor.EvaluatePost(objective, linkedJob, child, settings);
            switch (verdict.Decision)
            {
                case NebulaSupervisorDecision.Approve:
                    await CompleteJobAsync(linkedJob, objective, child, cancellationToken, allowLeaseTakeover: true);
                    break;
                case NebulaSupervisorDecision.PauseForApproval:
                    await PauseForApprovalAsync(
                        linkedJob,
                        objective,
                        child,
                        verdict.Reason,
                        cancellationToken,
                        allowLeaseTakeover: true);
                    break;
                case NebulaSupervisorDecision.Retry:
                    await RequeueOrFailAsync(
                        linkedJob,
                        objective,
                        settings,
                        verdict.Reason,
                        cancellationToken,
                        allowLeaseTakeover: true);
                    break;
                default:
                    await FailJobAsync(
                        linkedJob with { LastError = verdict.Reason },
                        verdict.Reason,
                        cancellationToken,
                        allowLeaseTakeover: true);
                    break;
            }
        }
    }

    private async Task<NebulaAutonomyJob> ApplyPreVerdictAsync(
        NebulaAutonomyJob job,
        NebulaObjective objective,
        NebulaAutonomySettings settings,
        NebulaSupervisorVerdict verdict,
        CancellationToken cancellationToken) =>
        verdict.Decision switch
        {
            NebulaSupervisorDecision.PauseForApproval => await PauseForApprovalAsync(
                job,
                objective,
                run: null,
                verdict.Reason,
                cancellationToken),
            NebulaSupervisorDecision.Retry => await RequeueOrFailAsync(
                job,
                objective,
                settings,
                verdict.Reason,
                cancellationToken),
            _ => await FailJobAsync(job, verdict.Reason, cancellationToken)
        };

    private async Task<NebulaAutonomyJob> CompleteJobAsync(
        NebulaAutonomyJob job,
        NebulaObjective objective,
        AgentRun run,
        CancellationToken cancellationToken,
        bool allowLeaseTakeover = false)
    {
        var now = DateTimeOffset.UtcNow;
        job = await jobStore.UpdateAsync(
            job with
            {
                Status = NebulaAutonomyJobStatus.Completed,
                LastError = null,
                LeaseOwner = null,
                LeaseExpiresAt = null,
                FinishedAt = now,
                Usage = job.Usage with
                {
                    Steps = run.Steps.Count,
                    ToolCalls = run.Steps.Count
                }
            },
            allowLeaseTakeover ? null : options.WorkerId,
            cancellationToken) ?? job;
        await objectiveStore.UpdateAsync(
            objective with { Status = NebulaObjectiveStatus.Completed },
            cancellationToken);
        await AddNotificationAsync(
            job,
            NebulaNotificationKind.Completed,
            NebulaNotificationSeverity.Success,
            "Objetivo autônomo concluído",
            $"{objective.Title} foi concluído com evidências registradas.",
            cancellationToken);
        await SavePresenceAsync(
            NebulaPresenceStatus.Resting,
            null,
            $"job:{job.Id:D}",
            "The autonomy job completed and the worker is resting.",
            cancellationToken);
        return job;
    }

    private async Task<NebulaAutonomyJob> PauseForApprovalAsync(
        NebulaAutonomyJob job,
        NebulaObjective objective,
        AgentRun? run,
        string reason,
        CancellationToken cancellationToken,
        bool allowLeaseTakeover = false)
    {
        job = await jobStore.UpdateAsync(
            job with
            {
                Status = NebulaAutonomyJobStatus.WaitingApproval,
                RunId = run?.Id ?? job.RunId,
                LastError = reason,
                HeartbeatAt = DateTimeOffset.UtcNow,
                LeaseExpiresAt = DateTimeOffset.UtcNow + options.LeaseDuration
            },
            allowLeaseTakeover ? null : options.WorkerId,
            cancellationToken) ?? job;
        await AddNotificationAsync(
            job,
            NebulaNotificationKind.ApprovalRequired,
            NebulaNotificationSeverity.Warning,
            "Aprovação necessária",
            $"{objective.Title}: {reason}",
            cancellationToken);
        await SavePresenceAsync(
            NebulaPresenceStatus.WaitingForUser,
            objective.Title,
            $"job:{job.Id:D}",
            "An autonomy job is waiting for operator approval.",
            cancellationToken);
        return job;
    }

    private async Task<NebulaAutonomyJob> RequeueOrFailAsync(
        NebulaAutonomyJob job,
        NebulaObjective objective,
        NebulaAutonomySettings settings,
        string reason,
        CancellationToken cancellationToken,
        bool allowLeaseTakeover = false)
    {
        if (job.Attempt + 1 >= settings.MaxAttempts)
        {
            return await FailJobAsync(
                job with { LastError = reason },
                reason,
                cancellationToken,
                allowLeaseTakeover);
        }

        return await RequeueJobAsync(
            job with { LastError = reason },
            objective,
            settings,
            reason,
            cancellationToken,
            allowLeaseTakeover);
    }

    private async Task<NebulaAutonomyJob> RequeueJobAsync(
        NebulaAutonomyJob job,
        NebulaObjective objective,
        NebulaAutonomySettings settings,
        string reason,
        CancellationToken cancellationToken,
        bool allowLeaseTakeover = false)
    {
        var now = DateTimeOffset.UtcNow;
        job = await jobStore.UpdateAsync(
            job with
            {
                Status = NebulaAutonomyJobStatus.Queued,
                Attempt = job.Attempt + 1,
                LeaseOwner = null,
                LeaseExpiresAt = null,
                LastError = reason,
                AvailableAt = now + TimeSpan.FromSeconds(settings.RetryBackoffSeconds),
                HeartbeatAt = now
            },
            allowLeaseTakeover ? null : options.WorkerId,
            cancellationToken) ?? job;
        await objectiveStore.UpdateAsync(
            objective with { Status = NebulaObjectiveStatus.Ready },
            cancellationToken);
        await AddNotificationAsync(
            job,
            NebulaNotificationKind.Info,
            NebulaNotificationSeverity.Info,
            "Nova tentativa autônoma agendada",
            $"{objective.Title}: {reason}",
            cancellationToken);
        await SavePresenceAsync(
            NebulaPresenceStatus.Idle,
            null,
            $"job:{job.Id:D}",
            "The autonomy job was scheduled for another attempt.",
            cancellationToken);
        return job;
    }

    private async Task<NebulaAutonomyJob> FailJobAsync(
        NebulaAutonomyJob job,
        string reason,
        CancellationToken cancellationToken,
        bool allowLeaseTakeover = false)
    {
        var now = DateTimeOffset.UtcNow;
        job = await jobStore.UpdateAsync(
            job with
            {
                Status = NebulaAutonomyJobStatus.Failed,
                LastError = reason,
                LeaseOwner = null,
                LeaseExpiresAt = null,
                FinishedAt = now
            },
            allowLeaseTakeover ? null : options.WorkerId,
            cancellationToken) ?? job;
        var objective = await objectiveStore.GetAsync(job.ObjectiveId, cancellationToken);
        if (objective is not null)
        {
            await objectiveStore.UpdateAsync(
                objective with { Status = NebulaObjectiveStatus.Failed },
                cancellationToken);
            await AddNotificationAsync(
                job,
                NebulaNotificationKind.Failed,
                NebulaNotificationSeverity.Critical,
                "Objetivo autônomo falhou",
                $"{objective.Title}: {reason}",
                cancellationToken);
        }

        await SavePresenceAsync(
            NebulaPresenceStatus.Blocked,
            null,
            $"job:{job.Id:D}",
            "An autonomy job failed.",
            cancellationToken);
        return job;
    }

    private bool IsBudgetExceeded(
        NebulaAutonomyJob job,
        AgentRun? run,
        TimeSpan elapsed,
        out string reason)
    {
        var budget = job.Budget;
        if (budget.HasDurationBudget && elapsed.TotalSeconds > budget.MaxDurationSeconds)
        {
            reason = $"The job exceeded its duration budget of {budget.MaxDurationSeconds} seconds.";
            return true;
        }

        if (run is null)
        {
            reason = string.Empty;
            return false;
        }

        if (budget.HasToolCallBudget && run.Steps.Count > budget.MaxToolCalls)
        {
            reason = $"The job exceeded its tool-call budget of {budget.MaxToolCalls}.";
            return true;
        }

        if (budget.HasTokenBudget && job.Usage.TotalTokens > budget.MaxTokens)
        {
            reason = $"The job exceeded its token budget of {budget.MaxTokens}.";
            return true;
        }

        if (budget.HasNetworkBudget && job.Usage.NetworkBytes > budget.MaxNetworkBytes)
        {
            reason = $"The job exceeded its network budget of {budget.MaxNetworkBytes} bytes.";
            return true;
        }

        reason = string.Empty;
        return false;
    }

    private async Task AddNotificationAsync(
        NebulaAutonomyJob job,
        NebulaNotificationKind kind,
        NebulaNotificationSeverity severity,
        string title,
        string message,
        CancellationToken cancellationToken)
    {
        try
        {
            await notificationStore.AddAsync(
                new NebulaAutonomyNotification(
                    Guid.NewGuid(),
                    job.UserId,
                    job.Workspace,
                    kind,
                    severity,
                    title,
                    message,
                    $"objective:{job.ObjectiveId:N}",
                    job.ObjectiveId,
                    job.Id,
                    job.RunId,
                    DateTimeOffset.UtcNow,
                    null),
                cancellationToken);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not persist autonomy notification for job {JobId}", job.Id);
        }
    }

    private async Task SavePresenceAsync(
        NebulaPresenceStatus status,
        string? activity,
        string context,
        string reason,
        CancellationToken cancellationToken)
    {
        try
        {
            var now = DateTimeOffset.UtcNow;
            var state = new NebulaPresenceState(status, activity, context, now, now, reason, now);
            if (presenceService is not null)
            {
                await presenceService.SaveAsync(
                    AutonomyPresenceScope,
                    state,
                    cancellationToken,
                    source: "autonomy-worker");
                return;
            }

            await identityService.SavePresenceAsync(
                state,
                cancellationToken,
                source: "autonomy-worker");
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not persist autonomy presence state {Status}", status);
        }
    }

    private NebulaPresenceScope AutonomyPresenceScope =>
        NebulaPresenceScope.Create(options.UserId, options.Workspace, "autonomy-worker");
}
