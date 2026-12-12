namespace Nebula.Core.Perception;

public enum NebulaPerceptionKind
{
    Unknown = 0,
    Image = 1,
    Screenshot = 2,
    Document = 3
}

public sealed record NebulaPerceptionRequest(
    string Path,
    string? Question = null,
    string? WorkspaceRoot = null);

public sealed record NebulaPerceptionRelatedFile(
    string Path,
    double Score,
    string Snippet);

public sealed record NebulaPerceptionResult(
    bool Success,
    string Path,
    long SizeBytes,
    NebulaPerceptionKind Kind,
    string Provider,
    string Summary,
    string? ExtractedText,
    IReadOnlyList<string> Observations,
    IReadOnlyList<NebulaPerceptionRelatedFile> RelatedFiles,
    string? Error = null);

public interface INebulaPerceptionService
{
    Task<NebulaPerceptionResult> AnalyzeAsync(
        NebulaPerceptionRequest request,
        CancellationToken cancellationToken = default);
}

public sealed class NebulaPerceptionOptions
{
    public bool Enabled { get; init; } = true;

    public string OcrCommand { get; init; } = "tesseract";

    public string OcrLanguage { get; init; } = "por+eng";

    public int TimeoutSeconds { get; init; } = 30;

    public int MaxFileBytes { get; init; } = 10 * 1024 * 1024;

    public int MaxExtractedCharacters { get; init; } = 20_000;

    public int MaxRelatedFiles { get; init; } = 5;

    public NebulaPerceptionOptions Normalize()
    {
        return new NebulaPerceptionOptions
        {
            Enabled = Enabled,
            OcrCommand = string.IsNullOrWhiteSpace(OcrCommand)
                ? "tesseract"
                : OcrCommand.Trim(),
            OcrLanguage = string.IsNullOrWhiteSpace(OcrLanguage)
                ? "por+eng"
                : OcrLanguage.Trim(),
            TimeoutSeconds = Math.Clamp(TimeoutSeconds, 1, 300),
            MaxFileBytes = Math.Clamp(MaxFileBytes, 1024, 100 * 1024 * 1024),
            MaxExtractedCharacters = Math.Clamp(
                MaxExtractedCharacters,
                256,
                500_000),
            MaxRelatedFiles = Math.Clamp(MaxRelatedFiles, 0, 25)
        };
    }
}
