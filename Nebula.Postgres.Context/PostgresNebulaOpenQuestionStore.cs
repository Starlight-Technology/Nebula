using Microsoft.EntityFrameworkCore;

using Nebula.Core.Learning;
using Nebula.Postgres.Context.Entities;

namespace Nebula.Postgres.Context;

public sealed class PostgresNebulaOpenQuestionStore(PostgresContext context)
    : INebulaOpenQuestionStore
{
    public async Task<NebulaOpenQuestion?> GetAsync(
        string userId,
        Guid questionId,
        CancellationToken cancellationToken = default)
    {
        var entity = await context.NebulaOpenQuestions.AsNoTracking()
            .SingleOrDefaultAsync(
                question => question.Id == questionId && question.UserId == userId,
                cancellationToken);
        return entity is null ? null : Map(entity);
    }

    public async Task<IReadOnlyList<NebulaOpenQuestion>> GetRecentAsync(
        string userId,
        string? workspace = null,
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        var query = context.NebulaOpenQuestions.AsNoTracking()
            .Where(question => question.UserId == userId);
        if (!string.IsNullOrWhiteSpace(workspace))
        {
            var normalizedWorkspace = workspace.Trim();
            query = query.Where(question => question.Workspace == normalizedWorkspace);
        }

        var entities = await query
            .OrderByDescending(question => question.Priority)
            .ThenByDescending(question => question.UpdatedAt)
            .Take(Math.Clamp(limit, 1, 500))
            .ToListAsync(cancellationToken);
        return entities.Select(Map).ToList();
    }

    public async Task<NebulaOpenQuestion> CreateIfAbsentAsync(
        NebulaOpenQuestion question,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(question);
        var existing = await context.NebulaOpenQuestions.AsNoTracking()
            .SingleOrDefaultAsync(
                candidate => candidate.UserId == question.UserId
                    && candidate.QuestionHash == question.QuestionHash,
                cancellationToken);
        if (existing is not null)
        {
            return Map(existing);
        }

        var entity = Map(question);
        if (entity.Version == Guid.Empty)
        {
            entity.Version = Guid.NewGuid();
        }

        context.NebulaOpenQuestions.Add(entity);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return Map(entity);
        }
        catch (DbUpdateException)
        {
            context.Entry(entity).State = EntityState.Detached;
            existing = await context.NebulaOpenQuestions.AsNoTracking()
                .SingleOrDefaultAsync(
                    candidate => candidate.UserId == question.UserId
                        && candidate.QuestionHash == question.QuestionHash,
                    cancellationToken);
            if (existing is not null)
            {
                return Map(existing);
            }

            throw;
        }
    }

    public async Task<NebulaOpenQuestion?> UpdateAsync(
        NebulaOpenQuestion question,
        CancellationToken cancellationToken = default)
    {
        var entity = await context.NebulaOpenQuestions
            .SingleOrDefaultAsync(
                candidate => candidate.Id == question.Id
                    && candidate.UserId == question.UserId,
                cancellationToken);
        if (entity is null)
        {
            return null;
        }

        if (question.Version != Guid.Empty && entity.Version != question.Version)
        {
            throw new InvalidOperationException(
                "The open question was modified by another operation. Reload and try again.");
        }

        entity.Workspace = question.Workspace;
        entity.Question = question.Question;
        entity.Motivation = question.Motivation;
        entity.ClosingCriterion = question.ClosingCriterion;
        entity.Origin = (int)question.Origin;
        entity.Status = (int)question.Status;
        entity.Priority = question.Priority;
        entity.EstimatedCost = question.EstimatedCost;
        entity.RelatedObjectiveId = question.RelatedObjectiveId;
        entity.ResearchAuthorized = question.ResearchAuthorized;
        entity.AuthorizedAt = question.AuthorizedAt;
        entity.AuthorizedBy = question.AuthorizedBy;
        entity.AnswerSummary = question.AnswerSummary;
        entity.QuestionHash = question.QuestionHash;
        entity.UpdatedAt = question.UpdatedAt;
        entity.ClosedAt = question.ClosedAt;

        if (question.Version != Guid.Empty)
        {
            context.Entry(entity).Property(value => value.Version).OriginalValue =
                question.Version;
        }

        entity.Version = Guid.NewGuid();
        await context.SaveChangesAsync(cancellationToken);
        return Map(entity);
    }

    public async Task<bool> DeleteAsync(
        string userId,
        Guid questionId,
        CancellationToken cancellationToken = default)
    {
        var deleted = await context.NebulaOpenQuestions
            .Where(question => question.Id == questionId && question.UserId == userId)
            .ExecuteDeleteAsync(cancellationToken);
        return deleted > 0;
    }

    public async Task<int> DeleteAllAsync(
        string userId,
        CancellationToken cancellationToken = default) =>
        await context.NebulaOpenQuestions
            .Where(question => question.UserId == userId)
            .ExecuteDeleteAsync(cancellationToken);

    private static NebulaOpenQuestionEntity Map(NebulaOpenQuestion question) => new()
    {
        Id = question.Id,
        UserId = question.UserId,
        Workspace = question.Workspace,
        Question = question.Question,
        Motivation = question.Motivation,
        ClosingCriterion = question.ClosingCriterion,
        Origin = (int)question.Origin,
        Status = (int)question.Status,
        Priority = question.Priority,
        EstimatedCost = question.EstimatedCost,
        RelatedObjectiveId = question.RelatedObjectiveId,
        ResearchAuthorized = question.ResearchAuthorized,
        AuthorizedAt = question.AuthorizedAt,
        AuthorizedBy = question.AuthorizedBy,
        AnswerSummary = question.AnswerSummary,
        QuestionHash = question.QuestionHash,
        CreatedAt = question.CreatedAt,
        UpdatedAt = question.UpdatedAt,
        ClosedAt = question.ClosedAt,
        Version = question.Version
    };

    private static NebulaOpenQuestion Map(NebulaOpenQuestionEntity entity) => new()
    {
        Id = entity.Id,
        UserId = entity.UserId,
        Workspace = entity.Workspace,
        Question = entity.Question,
        Motivation = entity.Motivation,
        ClosingCriterion = entity.ClosingCriterion,
        Origin = (NebulaOpenQuestionOrigin)entity.Origin,
        Status = (NebulaOpenQuestionStatus)entity.Status,
        Priority = entity.Priority,
        EstimatedCost = entity.EstimatedCost,
        RelatedObjectiveId = entity.RelatedObjectiveId,
        ResearchAuthorized = entity.ResearchAuthorized,
        AuthorizedAt = entity.AuthorizedAt,
        AuthorizedBy = entity.AuthorizedBy,
        AnswerSummary = entity.AnswerSummary,
        QuestionHash = entity.QuestionHash,
        CreatedAt = entity.CreatedAt,
        UpdatedAt = entity.UpdatedAt,
        ClosedAt = entity.ClosedAt,
        Version = entity.Version
    };
}
