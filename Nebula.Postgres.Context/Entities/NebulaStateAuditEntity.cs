namespace Nebula.Postgres.Context.Entities;

public sealed class NebulaStateAuditEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public int Kind { get; set; }

    public DateTimeOffset OccurredAt { get; set; } = DateTimeOffset.UtcNow;

    public string Source { get; set; } = string.Empty;

    public string? ContextId { get; set; }
}
