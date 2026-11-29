namespace Nebula.Postgres.Context.Entities;

public sealed class NebulaStateEntity
{
    public string StateKey { get; set; } = "default";

    public Guid Version { get; set; } = Guid.NewGuid();

    public string? IdentityJson { get; set; }

    public string? PresenceJson { get; set; }

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
