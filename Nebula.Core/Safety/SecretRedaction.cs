using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace Nebula.Core.Safety;

/// <summary>
/// Masks secret-like values before they reach logs or the UI.
/// </summary>
public static class SecretRedaction
{
    private static readonly Regex PrivateKeyPattern = new(
        @"-----BEGIN [A-Z ]*PRIVATE KEY-----.*?-----END [A-Z ]*PRIVATE KEY-----",
        RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex TokenPattern = new(
        @"\b(?:sk-[A-Za-z0-9_-]{16,}|xox[baprs]-[A-Za-z0-9-]{8,}|ghp_[A-Za-z0-9]{20,}|AKIA[0-9A-Z]{16}|AIza[0-9A-Za-z_-]{20,}|github_pat_[A-Za-z0-9_]{20,})\b",
        RegexOptions.Compiled);

    private static readonly Regex JwtPattern = new(
        @"\beyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}\b",
        RegexOptions.Compiled);

    private static readonly Regex KeyValuePattern = new(
        @"([""']?(?:api[_-]?key|apikey|secret|password|passwd|token|client[_-]?secret|access[_-]?key)[""']?\s*[:=]\s*(?:bearer\s+)?)(?:""[^""]*""|'[^']*'|[^""',\s}]{6,})",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex AuthorizationPattern = new(
        @"(authorization\s*[:=]\s*bearer\s+)[A-Za-z0-9._~+/=-]+",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly ConcurrentDictionary<string, int> DynamicSecrets =
        new(StringComparer.Ordinal);

    private const string Mask = "***";

    public static string? Apply(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        var result = PrivateKeyPattern.Replace(text, Mask);
        result = TokenPattern.Replace(result, Mask);
        result = JwtPattern.Replace(result, Mask);
        result = KeyValuePattern.Replace(result, match =>
            $"{match.Groups[1].Value}{Mask}");
        result = AuthorizationPattern.Replace(result, match =>
            $"{match.Groups[1].Value}{Mask}");
        foreach (var secret in DynamicSecrets.Keys.OrderByDescending(value => value.Length))
        {
            result = result.Replace(secret, Mask, StringComparison.Ordinal);
        }

        return result;
    }

    /// <summary>
    /// Registers an exact secret value for log/UI redaction while it is in
    /// active use. Dispose the returned scope to remove it from the registry.
    /// </summary>
    public static IDisposable RegisterDynamicSecret(string? secret)
    {
        if (string.IsNullOrWhiteSpace(secret) || secret.Length < 8)
        {
            return NoopRedactionScope.Instance;
        }

        DynamicSecrets.AddOrUpdate(secret, 1, (_, count) => count + 1);
        return new DynamicRedactionScope(secret);
    }

    private sealed class DynamicRedactionScope(string secret) : IDisposable
    {
        private int disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0)
            {
                return;
            }

            DynamicSecrets.AddOrUpdate(secret, 0, (_, count) => count - 1);
            DynamicSecrets.TryRemove(
                new KeyValuePair<string, int>(secret, 0));
        }
    }

    private sealed class NoopRedactionScope : IDisposable
    {
        public static NoopRedactionScope Instance { get; } = new();

        public void Dispose()
        {
        }
    }
}
