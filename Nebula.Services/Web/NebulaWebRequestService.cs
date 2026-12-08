using System.Net.Http.Headers;
using System.Text;

using Nebula.Core.Learning;
using Nebula.Core.Safety;
using Nebula.Core.Web;
using Nebula.Services.Learning;

namespace Nebula.Services.Web;

/// <summary>
/// Approval-gated HTTP write client. It never follows redirects and treats every
/// response body as external, untrusted data.
/// </summary>
public sealed class NebulaWebRequestService(
    HttpClient httpClient,
    WebResearchOptions options,
    IDomainRateLimiter rateLimiter) : INebulaWebRequestService
{
    private const int MaxRequestBodyBytes = 256 * 1024;
    private const int MaxUploadBytes = 5 * 1024 * 1024;
    private const int MaxResponseBytes = 2 * 1024 * 1024;

    private static readonly HashSet<string> AllowedContentTypes = new(
        StringComparer.OrdinalIgnoreCase)
    {
        "application/json",
        "application/x-www-form-urlencoded",
        "application/xml",
        "application/octet-stream",
        "text/plain",
        "text/xml"
    };

    private static readonly HashSet<string> AllowedResponseTypes = new(
        StringComparer.OrdinalIgnoreCase)
    {
        "application/json",
        "application/javascript",
        "application/xml",
        "application/xhtml+xml",
        "text/csv",
        "text/html",
        "text/plain",
        "text/xml"
    };

    private static readonly string[] SensitiveNameFragments =
    [
        ".env",
        ".ssh",
        "id_rsa",
        "id_ed25519",
        "credential",
        "secret",
        "password",
        "api_key",
        "apikey",
        "access_token",
        "auth_token"
    ];

    public async Task<NebulaWebResponse> SendAsync(
        NebulaWebRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var method = ToHttpMethod(request.Method);
        var validation = await PublicUrlPolicy.ValidateAsync(
            request.Url,
            options.AllowedHosts,
            options.BlockedHosts,
            cancellationToken);
        if (!validation.IsAllowed)
        {
            throw new InvalidOperationException(validation.Reason);
        }

        var body = request.Body ?? string.Empty;
        if (Encoding.UTF8.GetByteCount(body) > MaxRequestBodyBytes)
        {
            throw new InvalidOperationException(
                $"The browser request body exceeded the {MaxRequestBodyBytes} byte limit.");
        }

        using var content = CreateContent(request, body);
        using var message = new HttpRequestMessage(method, request.Url);
        message.Headers.UserAgent.ParseAdd(
            "NebulaBrowserBot/1.0 (+https://localhost/nebula)");
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/plain"));
        if (content is not null)
        {
            message.Content = content;
        }

        await rateLimiter.WaitAsync(new Uri(request.Url), cancellationToken);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken);
        timeout.CancelAfter(
            TimeSpan.FromSeconds(Math.Clamp(options.TimeoutSeconds, 1, 120)));

        using var response = await httpClient.SendAsync(
            message,
            HttpCompletionOption.ResponseHeadersRead,
            timeout.Token);
        var responseContentType = response.Content.Headers.ContentType?.MediaType;
        if (response.Content.Headers.ContentLength is > MaxResponseBytes)
        {
            throw new InvalidOperationException(
                $"The browser response exceeded the {MaxResponseBytes} byte limit.");
        }

        var responseBody = string.Empty;
        if (response.Content.Headers.ContentLength is not 0 &&
            IsTextResponse(responseContentType))
        {
            responseBody = await ReadLimitedResponseAsync(
                response.Content,
                MaxResponseBytes,
                timeout.Token);
        }
        else if (response.Content.Headers.ContentLength is > 0)
        {
            responseBody = "[binary or unsupported response body omitted]";
        }

        return new NebulaWebResponse(
            (int)response.StatusCode,
            response.ReasonPhrase,
            responseContentType,
            responseBody,
            response.Headers.Location);
    }

    private static HttpContent? CreateContent(
        NebulaWebRequest request,
        string body)
    {
        if (!string.IsNullOrWhiteSpace(request.UploadPath))
        {
            return CreateUploadContent(request);
        }

        if (body.Length == 0)
        {
            return null;
        }

        var contentType = NormalizeContentType(request.ContentType);
        return new StringContent(body, Encoding.UTF8, contentType);
    }

    private static HttpContent CreateUploadContent(NebulaWebRequest request)
    {
        var path = Path.GetFullPath(request.UploadPath!);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException(
                "The browser upload file does not exist.",
                path);
        }

        var info = new FileInfo(path);
        if (info.Length > MaxUploadBytes)
        {
            throw new InvalidOperationException(
                $"The browser upload exceeded the {MaxUploadBytes} byte limit.");
        }

        if (IsSensitiveName(info.Name))
        {
            throw new InvalidOperationException(
                "Uploading credential, token, .env, SSH or secret material is blocked.");
        }

        var fieldName = string.IsNullOrWhiteSpace(request.UploadFieldName)
            ? "file"
            : request.UploadFieldName.Trim();
        if (fieldName.Length is 0 or > 64 ||
            fieldName.Any(character =>
                !char.IsLetterOrDigit(character) &&
                character is not '_' and not '-' and not '.'))
        {
            throw new ArgumentException(
                "The browser upload field name must contain only letters, digits, '_', '-' or '.'.",
                nameof(request));
        }

        var content = new MultipartFormDataContent();
        var stream = File.OpenRead(path);
        var fileContent = new StreamContent(stream);
        fileContent.Headers.ContentType =
            new MediaTypeHeaderValue("application/octet-stream");
        content.Add(fileContent, fieldName, info.Name);
        if (!string.IsNullOrWhiteSpace(request.Body))
        {
            content.Add(new StringContent(request.Body, Encoding.UTF8), "body");
        }

        return content;
    }

    private static string NormalizeContentType(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "text/plain";
        }

        if (!MediaTypeHeaderValue.TryParse(value.Trim(), out var parsed) ||
            parsed.MediaType is null ||
            !AllowedContentTypes.Contains(parsed.MediaType))
        {
            throw new ArgumentException(
                "The browser request content type is not allowed. Use text/plain, " +
                "application/json, application/x-www-form-urlencoded, application/xml " +
                "or application/octet-stream.",
                nameof(value));
        }

        return parsed.MediaType;
    }

    private static async Task<string> ReadLimitedResponseAsync(
        HttpContent content,
        int maxBytes,
        CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        var total = 0;
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
        {
            total += read;
            if (total > maxBytes)
            {
                throw new InvalidOperationException(
                    $"The browser response exceeded the {maxBytes} byte limit.");
            }

            buffer.Write(chunk, 0, read);
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static bool IsTextResponse(string? contentType)
    {
        return string.IsNullOrWhiteSpace(contentType) ||
            AllowedResponseTypes.Contains(contentType);
    }

    private static bool IsSensitiveName(string name)
    {
        var normalized = name.Trim().ToLowerInvariant();
        return SensitiveNameFragments.Any(fragment =>
            normalized.Contains(fragment, StringComparison.Ordinal));
    }

    private static HttpMethod ToHttpMethod(NebulaWebRequestMethod method) =>
        method switch
        {
            NebulaWebRequestMethod.Post => HttpMethod.Post,
            NebulaWebRequestMethod.Put => HttpMethod.Put,
            NebulaWebRequestMethod.Patch => HttpMethod.Patch,
            NebulaWebRequestMethod.Delete => HttpMethod.Delete,
            _ => throw new ArgumentOutOfRangeException(nameof(method))
        };
}
