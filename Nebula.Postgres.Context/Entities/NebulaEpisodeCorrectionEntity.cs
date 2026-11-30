namespace Nebula.Postgres.Context.Entities;

public sealed class NebulaEpisodeCorrectionEntity
{
    public Guid Id { get; set; }
    public string UserId { get; set; } = string.Empty;
    public Guid EpisodeId { get; set; }
    public int Version { get; set; }
    public string PreviousAction { get; set; } = string.Empty;
    public string PreviousOutcome { get; set; } = string.Empty;
    public string PreviousProvenance { get; set; } = string.Empty;
    public string CorrectedAction { get; set; } = string.Empty;
    public string CorrectedOutcome { get; set; } = string.Empty;
    public string CorrectedProvenance { get; set; } = string.Empty;
    public DateTimeOffset CorrectedAt { get; set; }
    public string Source { get; set; } = string.Empty;
    public string InvalidatedMemoriesJson { get; set; } = "[]";
}
