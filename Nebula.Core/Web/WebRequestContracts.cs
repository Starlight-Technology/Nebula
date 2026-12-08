namespace Nebula.Core.Web;

/// <summary>
/// Write-oriented browser operations. Read-only navigation stays in the research tool.
/// </summary>
public enum NebulaWebRequestMethod
{
    Post = 0,
    Put = 1,
    Patch = 2,
    Delete = 3
}

/// <summary>
/// A single approval-gated HTTP write. Uploads are limited to one workspace file.
/// </summary>
public sealed record NebulaWebRequest(
    NebulaWebRequestMethod Method,
    string Url,
    string? Body = null,
    string? ContentType = null,
    string? UploadPath = null,
    string? UploadFieldName = null);

public sealed record NebulaWebResponse(
    int StatusCode,
    string? ReasonPhrase,
    string? ContentType,
    string Body,
    Uri? Location)
{
    public bool IsSuccess => StatusCode is >= 200 and <= 299;

    public bool IsRedirect => StatusCode is >= 300 and <= 399;
}

public interface INebulaWebRequestService
{
    Task<NebulaWebResponse> SendAsync(
        NebulaWebRequest request,
        CancellationToken cancellationToken = default);
}
