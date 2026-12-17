using System.Collections.Concurrent;
using System.Text;
using Nebula.Agent.Application.Events;
using Nebula.Agent.Data;
using Nebula.Core.Agent;
using Nebula.Core.Interactions;
using Nebula.Core.Operations;
using Nebula.Core.Projects;
using Nebula.Core.Safety;

namespace Nebula.Agent.Application;

public sealed class ApprovalUnavailableException() : InvalidOperationException(
    "A aprovação não corresponde a uma etapa pendente ou já possui continuação.");

public sealed class AgentRunOrchestrator : IAgentRunOrchestrator
{
    private readonly IAgentRunQueue _queue;
    private readonly IAgentRunEventPublisher _eventPublisher;
    private readonly IAgentRunStore? _runStore;
    private readonly ConcurrentDictionary<Guid, AgentRunStatus> _statusCache = new();

    public AgentRunOrchestrator(
        IAgentRunQueue queue,
        IAgentRunEventPublisher eventPublisher,
        IAgentRunStore? runStore = null)
    {
        _queue = queue;
        _eventPublisher = eventPublisher;
        _runStore = runStore;
    }

    public Task<Guid> RunAsync(AgentActionRunRequest request, CancellationToken cancellationToken = default) =>
        SubmitAsync(request, null, cancellationToken);

    private async Task<Guid> SubmitAsync(
        AgentActionRunRequest request, Guid? approvalStepId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var runId = Guid.NewGuid();
        request = request.BindToRun(runId);
        request.WorkspaceRoot = ReferenceWorkspace.Resolve(
            request.WorkspaceRoot,
            request.ConversationId).Root;
        var workItem = new AgentRunWorkItem(runId, request, cancellationToken);

        var initial = new AgentRunStatus(
            runId,
            "Running",
            0,
            request.MaxSteps ?? 10,
            request.Prompt,
            DateTimeOffset.UtcNow,
            null);

        AgentRun? agentRun = null;
        if (_runStore != null)
        {
            agentRun = new AgentRun(
                Id: runId,
                ConversationId: request.ConversationId,
                RequestId: request.RequestId,
                Prompt: request.Prompt,
                ModelName: request.ModelName,
                Status: "Running",
                StartedAt: initial.StartedAt,
                FinishedAt: null,
                Response: null,
                IsCancelled: false,
                Steps: [],
                CurrentPlan: "",
                Artifacts: [],
                Approvals: [],
                WorkspaceRoot: request.WorkspaceRoot,
                ParentRunId: request.ParentRunId);
            if (request.ApprovedAction is { } approved && _runStore is IAgentApprovalReservationStore reservations)
            {
                if (approvalStepId is not { } stepId ||
                    !await reservations.TryReserveApprovalAsync(agentRun, stepId, approved.OperationKind,
                        approved.Command, approved.TargetPath, cancellationToken))
                {
                    throw new ApprovalUnavailableException();
                }
            }
            else
            {
                await _runStore.SaveRunAsync(agentRun, CancellationToken.None);
            }
        }

        _statusCache[runId] = initial;
        try
        {
            await _queue.EnqueueAsync(workItem, cancellationToken);
        }
        catch (Exception failure)
        {
            var cancelled = failure is OperationCanceledException && cancellationToken.IsCancellationRequested;
            var terminal = initial with
            {
                Status = cancelled ? "Cancelled" : "Failed",
                FinishedAt = DateTimeOffset.UtcNow
            };
            _statusCache[runId] = terminal;
            if (_runStore is not null && agentRun is not null)
            {
                try
                {
                    await _runStore.SaveRunAsync(agentRun with
                    {
                        Status = terminal.Status,
                        FinishedAt = terminal.FinishedAt,
                        IsCancelled = cancelled,
                        Response = cancelled ? "Cancelled before enqueue." : "Could not enqueue the agent run."
                    }, CancellationToken.None);
                }
                catch (Exception persistenceFailure)
                {
                    throw new AggregateException("Failed to enqueue the run and record its outcome.",
                        failure, persistenceFailure);
                }
            }

            throw;
        }
        return runId;
    }

    public async Task<Guid> RunDryRunAsync(AgentActionRunRequest request, CancellationToken cancellationToken = default)
    {
        var dryRunRequest = new AgentActionRunRequest
        {
            ConversationId = request.ConversationId,
            RequestId = request.RequestId,
            Prompt = request.Prompt,
            Mode = request.Mode,
            ChatHistoryContext = request.ChatHistoryContext,
            ModelName = request.ModelName,
            UserId = request.UserId,
            ObjectiveId = request.ObjectiveId,
            AutonomyJobId = request.AutonomyJobId,
            MaxSteps = request.MaxSteps,
            MaxRetriesPerStep = request.MaxRetriesPerStep,
            WorkspaceRoot = request.WorkspaceRoot,
            ParentRunId = request.ParentRunId,
            ApprovedAction = request.ApprovedAction,
            ConversationApprovedCommands = request.ConversationApprovedCommands,
            DryRun = true
        };
        return await RunAsync(dryRunRequest, cancellationToken);
    }

    public async Task<Guid> ResumeAsync(AgentRun run, CancellationToken cancellationToken = default)
    {
        var unresolvedAction = run.Steps
            .LastOrDefault(step => step.OutcomeUnknown && step.ToolIdempotent != true);
        if (unresolvedAction is not null)
        {
            throw new InvalidOperationException(
                $"Run {run.Id} cannot resume automatically: step {unresolvedAction.Step}.{unresolvedAction.Attempt} " +
                $"({unresolvedAction.OperationKind}) was dispatched but its outcome was not persisted. " +
                "Inspect the target and external system before starting a new task.");
        }

        var request = new AgentActionRunRequest
        {
            ConversationId = run.ConversationId,
            RequestId = Guid.NewGuid(),
            Prompt = run.Prompt,
            Mode = InteractionMode.Agent,
            ChatHistoryContext = BuildResumeContext(run),
            ModelName = run.ModelName,
            MaxSteps = 20,
            MaxRetriesPerStep = 2,
            WorkspaceRoot = run.WorkspaceRoot,
            ParentRunId = run.Id
        };
        return await RunAsync(request, cancellationToken);
    }

    public async Task<Guid> RunApprovedCommandAsync(
        CommandExecution command,
        ApprovalScope scope,
        Guid conversationId,
        Guid requestId,
        CancellationToken cancellationToken = default)
    {
        var isTerminalCommand = command.OperationKind == OperationKind.TerminalCommand;
        var parentRunId = _runStore is null
            ? null
            : await _runStore.GetRunIdByStepIdAsync(command.StepId, cancellationToken);
        string? originalReadPrompt = null;
        if (command.OperationKind == OperationKind.FileRead &&
            parentRunId is { } id && _runStore is not null &&
            await _runStore.GetRunAsync(id, cancellationToken) is
                { Status: "AwaitingApproval", Steps: [var step] } parent &&
            parent.ConversationId == conversationId &&
            step.Id == command.StepId && step.OperationKind == OperationKind.FileRead &&
            step.SafetyDecision == CommandSafetyDecisionType.AskApproval &&
            !step.Success && step.TargetPath == command.TargetPath)
        {
            originalReadPrompt = parent.Prompt;
        }
        var request = new AgentActionRunRequest
        {
            ConversationId = conversationId,
            RequestId = requestId,
            Prompt = isTerminalCommand
                ? $"Executar comando aprovado: {command.Run}"
                : $"Executar acao aprovada ({command.OperationKind}): {command.Objective}",
            Mode = InteractionMode.Agent,
            ChatHistoryContext = isTerminalCommand
                ? $"[approved_command]\nObjective: {command.Objective}\nCommand: {command.Run}"
                : $"[approved_action]\nOperation: {command.OperationKind}\nObjective: {command.Objective}\nTarget: {command.TargetPath}",
            ModelName = "",
            MaxSteps = 10,
            MaxRetriesPerStep = 2,
            WorkspaceRoot = string.IsNullOrWhiteSpace(command.WorkingDirectory)
                ? null
                : command.WorkingDirectory,
            ParentRunId = parentRunId,
            ApprovedAction = new AgentApprovedAction
            {
                OriginalReadPrompt = originalReadPrompt,
                Objective = command.Objective,
                Command = command.Run,
                OperationKind = command.OperationKind,
                TargetPath = command.TargetPath,
                PlannedFiles = command.PlannedFiles,
                Content = command.Content,
                Language = command.Language,
                TemplateId = command.TemplateId,
                MigrationAction = command.MigrationAction,
                MigrationFramework = command.MigrationFramework,
                MigrationName = command.MigrationName,
                MigrationContext = command.MigrationContext,
                MigrationDryRun = command.MigrationDryRun,
                WebMethod = command.WebMethod,
                WebUrl = command.WebUrl,
                WebBody = command.WebBody,
                WebContentType = command.WebContentType,
                WebUploadPath = command.WebUploadPath,
                WebUploadFieldName = command.WebUploadFieldName,
                CalendarAction = command.CalendarAction,
                CalendarTitle = command.CalendarTitle,
                CalendarDescription = command.CalendarDescription,
                CalendarLocation = command.CalendarLocation,
                CalendarStartsAt = command.CalendarStartsAt,
                CalendarEndsAt = command.CalendarEndsAt,
                CalendarAllDay = command.CalendarAllDay,
                CalendarEventId = command.CalendarEventId,
                WorkingDirectory = command.WorkingDirectory,
                Scope = scope
            }
        };
        return await SubmitAsync(request, command.StepId, cancellationToken);
    }

    public Task CancelAsync(Guid runId)
    {
        if (_queue is Nebula.Agent.Infrastructure.Execution.AgentRunBackgroundService cancellation)
        {
            cancellation.Cancel(runId);
        }

        if (_statusCache.TryGetValue(runId, out var current))
        {
            _statusCache.TryUpdate(
                runId,
                new AgentRunStatus(runId, "Cancelled", 0, 0, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow),
                current);
        }

        return Task.CompletedTask;
    }

    public async Task<AgentRunStatus?> GetStatusAsync(Guid runId)
    {
        _statusCache.TryGetValue(runId, out var cached);
        if (_runStore is null || await _runStore.GetRunAsync(runId) is not { } run)
        {
            return cached;
        }

        var latest = run.Steps.LastOrDefault();
        return new AgentRunStatus(run.Id, run.Status, latest?.Step ?? 0,
            cached?.MaxSteps ?? 0, latest?.Objective ?? run.Prompt,
            run.StartedAt, run.FinishedAt);
    }

    public IAsyncEnumerable<AgentRunEvent> SubscribeAsync(Guid runId, CancellationToken cancellationToken = default)
        => _eventPublisher.Subscribe(runId, cancellationToken);

    internal static string BuildResumeContext(AgentRun run)
    {
        var sb = new StringBuilder();
        sb.AppendLine("[resumed_task]");
        sb.AppendLine("This task was interrupted and is being resumed. Continue from where it stopped using the plan and the last observation below. Do not restart from scratch.");
        sb.AppendLine();

        if (!string.IsNullOrWhiteSpace(run.CurrentPlan))
        {
            sb.AppendLine("Previous plan:");
            sb.AppendLine(run.CurrentPlan);
            sb.AppendLine();
        }

        var completedSteps = run.Steps
            .Where(step => step.Success)
            .OrderBy(step => step.Step)
            .ThenBy(step => step.Attempt)
            .TakeLast(12)
            .ToArray();
        if (completedSteps.Length > 0)
        {
            sb.AppendLine("Previously completed actions (do not repeat these actions):");
            foreach (var step in completedSteps)
            {
                sb.AppendLine($"- Step {step.Step}.{step.Attempt}: {step.OperationKind} completed successfully.");
            }

            sb.AppendLine();
        }

        if (run.Steps.Any(step => !step.Success))
        {
            sb.AppendLine(
                "At least one persisted action did not confirm success. Inspect the current state and evidence before retrying; " +
                "a failed response does not prove that a write or external side effect did not occur.");
            sb.AppendLine();
        }

        var unresolvedIdempotent = run.Steps
            .LastOrDefault(step => step.OutcomeUnknown && step.ToolIdempotent == true);
        if (unresolvedIdempotent is not null)
        {
            sb.AppendLine(
                $"Step {unresolvedIdempotent.Step}.{unresolvedIdempotent.Attempt} ({unresolvedIdempotent.OperationKind}) " +
                "was interrupted with no persisted result. Recheck the target before repeating this idempotent read.");
            sb.AppendLine();
        }

        var lastStep = run.Steps.LastOrDefault();
        if (lastStep is not null)
        {
            sb.AppendLine($"Last step: {lastStep.Step}.{lastStep.Attempt} {lastStep.Objective} (success: {lastStep.Success})");
            if (!string.IsNullOrWhiteSpace(lastStep.Command))
            {
                sb.AppendLine($"Last command: {lastStep.Command}");
            }
            if (!string.IsNullOrWhiteSpace(lastStep.StandardOutput))
            {
                sb.AppendLine(
                    $"Last output: {ExternalContentPolicy.WrapForPrompt(lastStep.StandardOutput, "command output")}");
            }
            if (!string.IsNullOrWhiteSpace(lastStep.StandardError))
            {
                sb.AppendLine(
                    $"Last error: {ExternalContentPolicy.WrapForPrompt(lastStep.StandardError, "command error")}");
            }
        }

        return sb.ToString();
    }
}
