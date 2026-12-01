namespace Nebula.Postgres.Context.Entities;

public sealed class NebulaObjectiveEntity
{
    public Guid Id { get; set; }

    public string Title { get; set; } = string.Empty;

    public int Origin { get; set; }

    public int Status { get; set; }

    public string SuccessCriteria { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? DueAt { get; set; }

    public int Priority { get; set; } = 50;

    public string DependsOnJson { get; set; } = "[]";

    public int EstimatedCost { get; set; }

    public string? WorkspaceRoot { get; set; }

    public Guid? ConversationId { get; set; }

    public int InitiativeLevel { get; set; }

    public string RiskClass { get; set; } = "local";

    public int MaxAttempts { get; set; } = 3;

    public int AttemptCount { get; set; }

    public Guid? LastRunId { get; set; }

    public DateTimeOffset? ApprovedAt { get; set; }

    public string? ApprovedBy { get; set; }

    public Guid Version { get; set; }

    public string UserId { get; set; } = string.Empty;
}
