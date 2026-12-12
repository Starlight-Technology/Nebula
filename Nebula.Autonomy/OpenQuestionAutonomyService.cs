using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Nebula.Core.Agent;
using Nebula.Core.Autonomy;
using Nebula.Core.Identity;
using Nebula.Core.Learning;
using Nebula.Services.Identity;

namespace Nebula.Autonomy;

public sealed class OpenQuestionAutonomyService(
    INebulaOpenQuestionStore questionStore,
    NebulaObjectiveService objectiveService,
    IAutonomyNotificationStore notificationStore,
    ILogger<OpenQuestionAutonomyService> logger,
    IAgentRunStore? runStore = null)
{
    private const int MaxQuestionsPerTick = 100;
    private const int MaxSuggestionsPerScan = 25;

    public async Task<int> ScanAsync(
        NebulaAutonomySettings settings,
        CancellationToken cancellationToken = default)
    {
        var questions = await questionStore.GetRecentAsync(
            settings.UserId,
            WorkspaceFilter(settings),
            MaxQuestionsPerTick,
            cancellationToken);

        var created = 0;
        foreach (var question in questions)
        {
            if (!question.ResearchAuthorized
                || question.Status != NebulaOpenQuestionStatus.Open
                || question.RelatedObjectiveId is not null)
            {
                continue;
            }

            try
            {
                if (await SuggestAsync(settings, question, cancellationToken))
                {
                    created++;
                    if (created >= MaxSuggestionsPerScan)
                    {
                        break;
                    }
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogWarning(
                    exception,
                    "Could not create an autonomy suggestion for open question {QuestionId}",
                    question.Id);
            }
        }

        return created;
    }

    public async Task<int> SyncAsync(
        NebulaAutonomySettings settings,
        CancellationToken cancellationToken = default)
    {
        var questions = await questionStore.GetRecentAsync(
            settings.UserId,
            WorkspaceFilter(settings),
            MaxQuestionsPerTick,
            cancellationToken);

        var changed = 0;
        foreach (var question in questions)
        {
            if (question.RelatedObjectiveId is not { } objectiveId)
            {
                continue;
            }

            try
            {
                if (await SyncQuestionAsync(settings, question, objectiveId, cancellationToken))
                {
                    changed++;
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogWarning(
                    exception,
                    "Could not synchronize open question {QuestionId} with objective {ObjectiveId}",
                    question.Id,
                    objectiveId);
            }
        }

        return changed;
    }

    private async Task<bool> SuggestAsync(
        NebulaAutonomySettings settings,
        NebulaOpenQuestion question,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var objectiveId = DeterministicGuid(
            $"open-question:{question.Id:N}:v{question.Version:N}");
        var existing = await objectiveService.GetAsync(objectiveId, cancellationToken);
        if (existing is not null)
        {
            await LinkQuestionAsync(question, objectiveId, now, cancellationToken);
            return false;
        }

        var workspace = string.IsNullOrWhiteSpace(question.Workspace)
            ? (string.IsNullOrWhiteSpace(settings.Workspace) ? null : settings.Workspace)
            : question.Workspace;
        var objective = new NebulaObjective(
            objectiveId,
            Trim($"Pesquisar pergunta aberta: {question.Question}", 256),
            NebulaObjectiveOrigin.SystemSuggestion,
            NebulaObjectiveStatus.Proposed,
            Trim(
                $"Investigar a pergunta e registrar evidencias. Criterio de encerramento: {question.ClosingCriterion}",
                2000),
            now,
            DueAt: null,
            Priority: question.Priority,
            DependsOn: null,
            EstimatedCost: question.EstimatedCost,
            WorkspaceRoot: workspace,
            ConversationId: null,
            InitiativeLevel: NebulaInitiativeLevel.SuggestOnly,
            RiskClass: "read-only",
            MaxAttempts: 2,
            AttemptCount: 0,
            LastRunId: null,
            ApprovedAt: null,
            ApprovedBy: null,
            Version: Guid.NewGuid(),
            UserId: settings.UserId);

        var stored = await objectiveService.CreateIfAbsentAsync(objective, cancellationToken);
        await LinkQuestionAsync(question, stored.Id, now, cancellationToken);
        await AddNotificationAsync(
            settings.UserId,
            workspace ?? settings.Workspace,
            NebulaNotificationKind.Discovery,
            NebulaNotificationSeverity.Info,
            "Nova sugestao de pesquisa",
            $"Pergunta aberta autorizada: {question.Question}. Aprove o objetivo para autorizar a pesquisa.",
            question.Id,
            stored.Id,
            now,
            cancellationToken);

        logger.LogInformation(
            "Autonomy created suggestion {ObjectiveId} for open question {QuestionId}",
            stored.Id,
            question.Id);
        return true;
    }

    private async Task<bool> SyncQuestionAsync(
        NebulaAutonomySettings settings,
        NebulaOpenQuestion question,
        Guid objectiveId,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var objective = await objectiveService.GetAsync(objectiveId, cancellationToken);
        if (objective is null)
        {
            return await UpdateQuestionAsync(
                question with
                {
                    Status = question.Status == NebulaOpenQuestionStatus.Researching
                        ? NebulaOpenQuestionStatus.Open
                        : question.Status,
                    RelatedObjectiveId = null,
                    UpdatedAt = now
                },
                cancellationToken);
        }

        switch (objective.Status)
        {
            case NebulaObjectiveStatus.Ready:
            case NebulaObjectiveStatus.Running:
                if (question.Status != NebulaOpenQuestionStatus.Open)
                {
                    return false;
                }

                return await UpdateQuestionAsync(
                    question with
                    {
                        Status = NebulaOpenQuestionStatus.Researching,
                        UpdatedAt = now
                    },
                    cancellationToken);

            case NebulaObjectiveStatus.Completed:
                if (question.Status is NebulaOpenQuestionStatus.Answered
                    or NebulaOpenQuestionStatus.Abandoned)
                {
                    return false;
                }

                var answer = await GetRunResponseAsync(objective.LastRunId, cancellationToken);
                if (string.IsNullOrWhiteSpace(answer))
                {
                    return false;
                }

                var updated = await UpdateQuestionAsync(
                    question with
                    {
                        Status = NebulaOpenQuestionStatus.Answered,
                        AnswerSummary = Trim(
                            answer.Trim(),
                            NebulaOpenQuestion.MaxAnswerSummaryLength),
                        ClosedAt = now,
                        UpdatedAt = now
                    },
                    cancellationToken);
                if (!updated)
                {
                    return false;
                }

                await AddNotificationAsync(
                    settings.UserId,
                    NotificationWorkspace(settings, question),
                    NebulaNotificationKind.Completed,
                    NebulaNotificationSeverity.Success,
                    "Pergunta respondida pela autonomia",
                    $"A pergunta foi pesquisada e respondida: {question.Question}.",
                    question.Id,
                    objective.Id,
                    now,
                    cancellationToken);
                return true;

            case NebulaObjectiveStatus.Failed:
            case NebulaObjectiveStatus.Cancelled:
                if (question.Status is not (NebulaOpenQuestionStatus.Open
                    or NebulaOpenQuestionStatus.Researching))
                {
                    return false;
                }

                var reopened = await UpdateQuestionAsync(
                    question with
                    {
                        Status = NebulaOpenQuestionStatus.Open,
                        RelatedObjectiveId = null,
                        AnswerSummary = null,
                        ClosedAt = null,
                        UpdatedAt = now
                    },
                    cancellationToken);
                if (!reopened)
                {
                    return false;
                }

                await AddNotificationAsync(
                    settings.UserId,
                    NotificationWorkspace(settings, question),
                    NebulaNotificationKind.Failed,
                    NebulaNotificationSeverity.Warning,
                    "Pesquisa autonoma interrompida",
                    $"A pergunta voltou ao backlog apos o objetivo {objective.Id} terminar como {objective.Status}.",
                    question.Id,
                    objective.Id,
                    now,
                    cancellationToken);
                return true;

            default:
                return false;
        }
    }

    private async Task<string?> GetRunResponseAsync(
        Guid? runId,
        CancellationToken cancellationToken)
    {
        if (runStore is null || runId is not { } id)
        {
            return null;
        }

        var run = await runStore.GetRunAsync(id, cancellationToken);
        return run?.Response;
    }

    private async Task<bool> UpdateQuestionAsync(
        NebulaOpenQuestion question,
        CancellationToken cancellationToken)
    {
        if (!question.IsValid(out var error))
        {
            throw new ArgumentException(error, nameof(question));
        }

        return await questionStore.UpdateAsync(question, cancellationToken) is not null;
    }

    private Task AddNotificationAsync(
        string userId,
        string workspace,
        NebulaNotificationKind kind,
        NebulaNotificationSeverity severity,
        string title,
        string message,
        Guid questionId,
        Guid objectiveId,
        DateTimeOffset now,
        CancellationToken cancellationToken) =>
        notificationStore.AddAsync(
            new NebulaAutonomyNotification(
                Guid.NewGuid(),
                userId,
                workspace,
                kind,
                severity,
                title,
                Trim(message, 4000),
                GroupKey: $"open-question:{questionId:N}",
                ObjectiveId: objectiveId,
                JobId: null,
                RunId: null,
                CreatedAt: now,
                ReadAt: null),
            cancellationToken);

    private async Task LinkQuestionAsync(
        NebulaOpenQuestion question,
        Guid objectiveId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (question.RelatedObjectiveId == objectiveId)
        {
            return;
        }

        await UpdateQuestionAsync(
            question with
            {
                RelatedObjectiveId = objectiveId,
                UpdatedAt = now
            },
            cancellationToken);
    }

    private static string? WorkspaceFilter(NebulaAutonomySettings settings) =>
        string.IsNullOrWhiteSpace(settings.Workspace) ? null : settings.Workspace;

    private static string NotificationWorkspace(
        NebulaAutonomySettings settings,
        NebulaOpenQuestion question) =>
        string.IsNullOrWhiteSpace(question.Workspace)
            ? settings.Workspace
            : question.Workspace;

    private static Guid DeterministicGuid(string value)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return new Guid(hash.AsSpan(0, 16));
    }

    private static string Trim(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}
