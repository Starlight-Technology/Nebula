namespace Nebula.Postgres.Context.Entities;

public sealed class NebulaSemanticMemoryEntity
{
    public Guid Id { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string Scope { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;
    public string Statement { get; set; } = string.Empty;
    public Guid SourceEpisodeId { get; set; }
    public string Provenance { get; set; } = string.Empty;
    public double Confidence { get; set; }
    public int Status { get; set; }
    public int Kind { get; set; }
    public int Sensitivity { get; set; }
    public string SourceEpisodeIdsJson { get; set; } = "[]";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? LastValidatedAt { get; set; }
}
