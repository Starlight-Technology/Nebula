using Nebula.Core.Identity;
using Nebula.Core.Safety;

namespace Nebula.Agent.Application;

public sealed class NebulaEpisodeMemoryService(
    INebulaEpisodeStore store,
    ILogger logger,
    NebulaSemanticMemoryService? semanticMemoryService = null,
    NebulaProceduralMemoryService? proceduralMemoryService = null,
    NebulaEpisodeConsolidationService? consolidationService = null)
{
    public static readonly TimeSpan DefaultRetention = TimeSpan.FromDays(180);

    public async Task TryRecordCompletedRunAsync(
        string userId,
        AgentActionRunRequest request,
        ConversationTurn turn,
        CancellationToken cancellationToken = default)
    {
        if (request.DryRun || turn.IsDryRun || turn.ActionStatus != ActionExecutionStatus.Completed)
        {
            return;
        }

        try
        {
            var occurredAt = DateTimeOffset.UtcNow;
            var workspace = Path.GetFullPath(string.IsNullOrWhiteSpace(request.WorkspaceRoot)
                ? Path.Combine(Path.GetTempPath(), "nebula-workspace", request.ConversationId.ToString("N"))
                : request.WorkspaceRoot);
            var successfulActions = turn.Commands
                .Where(command => command.ExitCode == 0 || (command.ExitCode is null && command.Executed))
                .Select(command => $"{command.OperationKind}: {command.Objective}")
                .Distinct(StringComparer.Ordinal)
                .Take(20);
            var action = successfulActions.Any()
                ? string.Join("\n", successfulActions)
                : "Tarefa concluida sem comando registrado.";
            var observations = turn.ActionEvents
                .Where(actionEvent => actionEvent.Kind is ActionExecutionEventKind.Observation
                    or ActionExecutionEventKind.ActionCompleted)
                .TakeLast(10)
                .Select(actionEvent => actionEvent.Message)
                .Where(message => !string.IsNullOrWhiteSpace(message));
            var observation = string.Join("\n", observations);
            if (string.IsNullOrWhiteSpace(observation))
            {
                observation = turn.Response;
            }

            var evidence = turn.Evidence
                .Take(100)
                .Select(value => $"{value.Id:N}|{value.OperationKind}|{value.ContentHash ?? "no-hash"}")
                .ToList();
            var episode = new NebulaAutobiographicalEpisode(
                request.RequestId,
                string.IsNullOrWhiteSpace(userId) ? "default" : userId.Trim(),
                request.ConversationId,
                request.RunId ?? request.RequestId,
                occurredAt,
                workspace,
                Bound(SecretRedaction.Apply(request.Prompt), 2000),
                Bound(SecretRedaction.Apply(action), 4000),
                Bound(SecretRedaction.Apply(observation), 4000),
                Bound(SecretRedaction.Apply(turn.Response), 2000),
                request.ObjectiveId is null ? ["user", "nebula"] : ["user", "nebula", "autonomy"],
                evidence,
                turn.Evidence.Count > 0 ? 1d : 0.8d,
                BuildProvenance(request),
                occurredAt + DefaultRetention);

            if (!episode.IsValid(out var validationError))
            {
                logger.Log($"[EPISODIC-MEMORY] Completed run was not recorded: {validationError}");
                return;
            }

            var savedEpisode = await store.SaveIfAbsentAsync(episode, cancellationToken);
            NebulaSemanticMemoryFact? semanticProposal = null;
            if (semanticMemoryService is not null)
            {
                semanticProposal = await semanticMemoryService.ProposeFromEpisodeAsync(
                    savedEpisode.UserId,
                    savedEpisode.Id,
                    cancellationToken);
            }

            if (proceduralMemoryService is not null)
            {
                await proceduralMemoryService.ProposeFromEpisodeAsync(
                    savedEpisode.UserId,
                    savedEpisode.Id,
                    cancellationToken);
            }

            if (consolidationService is not null && semanticProposal is not null)
            {
                var report = await consolidationService.AnalyzeEpisodeAsync(
                    savedEpisode.UserId,
                    savedEpisode.Id,
                    cancellationToken: cancellationToken);
                if (report.PotentialConflicts.Count > 0)
                {
                    await semanticMemoryService!.MarkConflictedAsync(
                        savedEpisode.UserId,
                        semanticProposal.Id,
                        cancellationToken);
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.Log($"[EPISODIC-MEMORY] Store failed (non-fatal): {exception.Message}");
        }
    }

    private static string BuildProvenance(AgentActionRunRequest request)
    {
        var run = (request.RunId ?? request.RequestId).ToString("N");
        if (request.ObjectiveId is null && request.AutonomyJobId is null)
        {
            return $"agent-run:{run}";
        }

        var value = $"agent-run:{run}";
        if (request.ObjectiveId is { } objectiveId)
        {
            value += $"|objective:{objectiveId:N}";
        }
        if (request.AutonomyJobId is { } jobId)
        {
            value += $"|job:{jobId:N}";
        }
        return value.Length <= 256 ? value : value[..256];
    }

    private static string Bound(string? value, int maximumLength)
    {
        var text = (value ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            return "Sem detalhes registrados.";
        }

        return text.Length <= maximumLength ? text : text[..maximumLength];
    }
}
