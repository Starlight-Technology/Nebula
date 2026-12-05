using Microsoft.Extensions.Configuration;

namespace Nebula.Services.Learning;

public sealed class WebResearchOptions
{
    public const string SectionName = "WebResearch";

    public string Provider { get; set; } = "Free";

    public string ApiKey { get; set; } = string.Empty;

    public int MaxResults { get; set; } = 5;

    public int TimeoutSeconds { get; set; } = 20;

    public int CacheDays { get; set; } = 7;

    public int RateLimitMilliseconds { get; set; } = 1000;

    /// <summary>
    /// Optional host allowlist for outbound research. Empty means any public host.
    /// Entries also allow subdomains (example.com matches docs.example.com).
    /// </summary>
    public List<string> AllowedHosts { get; set; } = [];

    /// <summary>
    /// Hosts explicitly blocked before any network request.
    /// </summary>
    public List<string> BlockedHosts { get; set; } = [];

    public static WebResearchOptions FromConfiguration(
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        return new WebResearchOptions
        {
            Provider = Read(
                configuration,
                "Provider",
                "Free"),
            ApiKey = Read(
                configuration,
                "ApiKey",
                string.Empty),
            MaxResults = ReadInt(
                configuration,
                "MaxResults",
                defaultValue: 5,
                minimum: 1,
                maximum: 20),
            TimeoutSeconds = ReadInt(
                configuration,
                "TimeoutSeconds",
                defaultValue: 20,
                minimum: 1,
                maximum: 120),
            CacheDays = ReadInt(
                configuration,
                "CacheDays",
                defaultValue: 7,
                minimum: 1,
                maximum: 90),
            RateLimitMilliseconds = ReadInt(
                configuration,
                "RateLimitMilliseconds",
                defaultValue: 1000,
                minimum: 100,
                maximum: 10000),
            AllowedHosts = ReadList(configuration, "AllowedHosts"),
            BlockedHosts = ReadList(configuration, "BlockedHosts")
        };
    }

    private static string Read(
        IConfiguration configuration,
        string key,
        string defaultValue)
    {
        var configured = configuration[$"{SectionName}:{key}"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured.Trim();
        }

        var environment = Environment.GetEnvironmentVariable(
            $"{SectionName}__{key}");
        return string.IsNullOrWhiteSpace(environment)
            ? defaultValue
            : environment.Trim();
    }

    private static List<string> ReadList(
        IConfiguration configuration,
        string key)
    {
        var value = Read(configuration, key, string.Empty);
        return value
            .Split(
                [',', ';', ' '],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static int ReadInt(
        IConfiguration configuration,
        string key,
        int defaultValue,
        int minimum,
        int maximum)
    {
        var value = Read(configuration, key, defaultValue.ToString());
        return int.TryParse(value, out var parsed)
            ? Math.Clamp(parsed, minimum, maximum)
            : defaultValue;
    }
}

public sealed class SearXngSearchOptions
{
    public const string SectionName = "Research:SearXng";

    public bool Enabled { get; set; } = true;

    public string BaseUrl { get; set; } = "http://localhost:8080";

    public int MaxResults { get; set; } = 10;

    public int TimeoutSeconds { get; set; } = 20;

    public string Language { get; set; } = "pt-BR";

    public int SafeSearch { get; set; } = 1;

    public string Categories { get; set; } = "general";
}
