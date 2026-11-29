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
}
