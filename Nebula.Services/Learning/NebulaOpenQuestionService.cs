using Nebula.Core.Learning;
using Nebula.Services.Identity;

namespace Nebula.Services.Learning;

/// <summary>
/// Manages the operator-visible backlog of open questions. Curiosity is a
/// backlog item, not permission: only explicitly authorized questions may be
/// researched by an autonomous worker.
/// </summary>
public sealed class NebulaOpenQuestionService(
    INebulaOpenQuestionStore store,
    NebulaObjectiveService? objectiveService = null,
    TimeProvider? timeProvider = null)
{
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;

    public Task<NebulaOpenQuestion?> GetAsync(
        string userId,
        Guid questionId,
        CancellationToken cancellationToken = default) =>
        store.GetAsync(userId, questionId, cancellationToken);

    public Task<IReadOnlyList<NebulaOpenQuestion>> GetRecentAsync(
        string userId,
        string? workspace = null,
        int limit = 100,
        CancellationToken cancellationToken = default) =>
        store.GetRecentAsync(userId, workspace, limit, cancellationToken);

    public async Task<NebulaOpenQuestion> CreateAsync(
        string userId,
        string workspace,
        string question,
        string motivation,
        string closingCriterion,
        int priority = 50,
        int estimatedCost = 1,
        Guid? relatedObjectiveId = null,
        NebulaOpenQuestionOrigin origin = NebulaOpenQuestionOrigin.Operator,
        string? authorizedBy = null,
        CancellationToken cancellationToken = default)
    {
        await ValidateObjectiveLinkAsync(
            userId,
            relatedObjectiveId,
            cancellationToken);

        var now = clock.GetUtcNow();
        var normalizedUserId = NormalizeRequired(userId, "userId");
        var normalizedWorkspace = NormalizeOptional(workspace);
        var normalizedQuestion = NormalizeRequired(question, "question");
        var normalizedMotivation = NormalizeRequired(motivation, "motivation");
        var normalizedCriterion = NormalizeRequired(
            closingCriterion,
            "closingCriterion");
        var normalizedAuthorizedBy = NormalizeOptional(authorizedBy);

        var candidate = new NebulaOpenQuestion
        {
            UserId = normalizedUserId,
            Workspace = normalizedWorkspace,
            Question = normalizedQuestion,
            Motivation = normalizedMotivation,
            ClosingCriterion = normalizedCriterion,
            Origin = origin,
            Status = NebulaOpenQuestionStatus.Open,
            Priority = Math.Clamp(priority, 0, 100),
            EstimatedCost = Math.Max(estimatedCost, 0),
            RelatedObjectiveId = relatedObjectiveId,
            ResearchAuthorized = origin == NebulaOpenQuestionOrigin.Operator,
            AuthorizedAt = origin == NebulaOpenQuestionOrigin.Operator ? now : null,
            AuthorizedBy = origin == NebulaOpenQuestionOrigin.Operator
                ? string.IsNullOrWhiteSpace(normalizedAuthorizedBy)
                    ? "operator"
                    : normalizedAuthorizedBy
                : null,
            QuestionHash = KnowledgeHash.CreateOpenQuestion(
                normalizedUserId,
                normalizedWorkspace,
                normalizedQuestion),
            CreatedAt = now,
            UpdatedAt = now
        };

        Validate(candidate);
        return await store.CreateIfAbsentAsync(candidate, cancellationToken);
    }

    public async Task<NebulaOpenQuestion> AuthorizeResearchAsync(
        string userId,
        Guid questionId,
        string authorizedBy,
        CancellationToken cancellationToken = default)
    {
        var question = await RequireAsync(userId, questionId, cancellationToken);
        if (question.ResearchAuthorized)
        {
            return question;
        }

        var normalizedAuthorizedBy = NormalizeRequired(authorizedBy, "authorizedBy");
        var now = clock.GetUtcNow();
        return await SaveAsync(
            question with
            {
                ResearchAuthorized = true,
                AuthorizedAt = now,
                AuthorizedBy = normalizedAuthorizedBy,
                UpdatedAt = now
            },
            cancellationToken);
    }

    public async Task<NebulaOpenQuestion> ChangeStatusAsync(
        string userId,
        Guid questionId,
        NebulaOpenQuestionStatus status,
        string? answerSummary = null,
        CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(status))
        {
            throw new ArgumentException("Invalid open question status.", nameof(status));
        }

        var question = await RequireAsync(userId, questionId, cancellationToken);
        if (!CanTransition(question.Status, status))
        {
            throw new InvalidOperationException(
                $"Cannot change an open question from {question.Status} to {status}.");
        }

        var normalizedAnswer = NormalizeOptional(answerSummary);
        if (status == NebulaOpenQuestionStatus.Answered
            && string.IsNullOrWhiteSpace(normalizedAnswer))
        {
            throw new ArgumentException(
                "An answered question requires an answer summary.",
                nameof(answerSummary));
        }

        var now = clock.GetUtcNow();
        return await SaveAsync(
            question with
            {
                Status = status,
                AnswerSummary = status == NebulaOpenQuestionStatus.Answered
                    ? normalizedAnswer
                    : question.AnswerSummary,
                ClosedAt = status is NebulaOpenQuestionStatus.Answered
                    or NebulaOpenQuestionStatus.Abandoned
                        ? now
                        : null,
                UpdatedAt = now
            },
            cancellationToken);
    }

    public Task<bool> DeleteAsync(
        string userId,
        Guid questionId,
        CancellationToken cancellationToken = default) =>
        store.DeleteAsync(userId, questionId, cancellationToken);

    private async Task<NebulaOpenQuestion> RequireAsync(
        string userId,
        Guid questionId,
        CancellationToken cancellationToken)
    {
        var question = await store.GetAsync(userId, questionId, cancellationToken);
        return question ?? throw new InvalidOperationException(
            $"Open question '{questionId}' was not found for this user.");
    }

    private async Task<NebulaOpenQuestion> SaveAsync(
        NebulaOpenQuestion question,
        CancellationToken cancellationToken)
    {
        Validate(question);
        return await store.UpdateAsync(question, cancellationToken)
            ?? throw new InvalidOperationException(
                $"Open question '{question.Id}' was not found for this user.");
    }

    private async Task ValidateObjectiveLinkAsync(
        string userId,
        Guid? relatedObjectiveId,
        CancellationToken cancellationToken)
    {
        if (relatedObjectiveId is null || objectiveService is null)
        {
            return;
        }

        var objective = await objectiveService.GetAsync(
            relatedObjectiveId.Value,
            cancellationToken);
        if (objective is null)
        {
            throw new ArgumentException(
                $"Related objective '{relatedObjectiveId}' does not exist.",
                nameof(relatedObjectiveId));
        }

        if (!string.IsNullOrWhiteSpace(objective.UserId)
            && !string.Equals(objective.UserId, userId, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException(
                "The related objective belongs to another user.");
        }
    }

    private static bool CanTransition(
        NebulaOpenQuestionStatus current,
        NebulaOpenQuestionStatus next) =>
        current == next
        || next == NebulaOpenQuestionStatus.Abandoned
        || (current, next) switch
        {
            (NebulaOpenQuestionStatus.Open, NebulaOpenQuestionStatus.Researching) => true,
            (NebulaOpenQuestionStatus.Open, NebulaOpenQuestionStatus.Answered) => true,
            (NebulaOpenQuestionStatus.Researching, NebulaOpenQuestionStatus.Open) => true,
            (NebulaOpenQuestionStatus.Researching, NebulaOpenQuestionStatus.Answered) => true,
            (NebulaOpenQuestionStatus.Answered, NebulaOpenQuestionStatus.Open) => true,
            (NebulaOpenQuestionStatus.Abandoned, NebulaOpenQuestionStatus.Open) => true,
            _ => false
        };

    private static void Validate(NebulaOpenQuestion question)
    {
        if (!question.IsValid(out var error))
        {
            throw new ArgumentException(error);
        }
    }

    private static string NormalizeRequired(string value, string name)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException($"{name} is required.", name);
        }

        return value.Trim();
    }

    private static string NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();
}
