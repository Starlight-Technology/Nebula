namespace Nebula.Postgres.Context.Entities;

public sealed class NebulaOpenQuestionEntity
{
    public Guid Id { get; set; }

    public string UserId { get; set; } = string.Empty;

    public string Workspace { get; set; } = string.Empty;

    public string Question { get; set; } = string.Empty;

    public string Motivation { get; set; } = string.Empty;

    public string ClosingCriterion { get; set; } = string.Empty;

    public int Origin { get; set; }

    public int Status { get; set; }

    public int Priority { get; set; } = 50;

    public int EstimatedCost { get; set; }

    public Guid? RelatedObjectiveId { get; set; }

    public bool ResearchAuthorized { get; set; }

    public DateTimeOffset? AuthorizedAt { get; set; }

    public string? AuthorizedBy { get; set; }

    public string? AnswerSummary { get; set; }

    public string QuestionHash { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public DateTimeOffset? ClosedAt { get; set; }

    public Guid Version { get; set; }
}
