namespace Nebula.Postgres.Context.Entities;

public sealed class NebulaProceduralMemoryEntity
{
    public Guid Id { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string Workspace { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string PreconditionsJson { get; set; } = "[]";
    public string StepsJson { get; set; } = "[]";
    public int Risk { get; set; }
    public string RiskNotesJson { get; set; } = "[]";
    public int Version { get; set; }
    public string SourceEpisodeIdsJson { get; set; } = "[]";
    public string EvidenceJson { get; set; } = "[]";
    public double Confidence { get; set; }
    public int Status { get; set; }
    public int Sensitivity { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? LastValidatedAt { get; set; }
}
