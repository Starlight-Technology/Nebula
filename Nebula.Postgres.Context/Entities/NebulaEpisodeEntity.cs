namespace Nebula.Postgres.Context.Entities;

public sealed class NebulaEpisodeEntity
{
    public Guid Id { get; set; }
    public string UserId { get; set; } = string.Empty;
    public Guid ConversationId { get; set; }
    public Guid RunId { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public string Workspace { get; set; } = string.Empty;
    public string Objective { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string Observation { get; set; } = string.Empty;
    public string Outcome { get; set; } = string.Empty;
    public string ParticipantsJson { get; set; } = "[]";
    public string EvidenceJson { get; set; } = "[]";
    public double Confidence { get; set; }
    public string Provenance { get; set; } = string.Empty;
    public DateTimeOffset? ExpiresAt { get; set; }
}
