using System.Text.RegularExpressions;
using Nebula.Core.Identity;

namespace Nebula.Agent.Application;

/// <summary>
/// Deterministic classifier that flags memories containing credentials or personal data.
/// Sensitive memories stay reviewable but are never recalled automatically. False positives
/// are acceptable: they only hide a memory from automatic recall.
/// </summary>
public static class NebulaMemorySensitivityClassifier
{
    private static readonly Regex PrivateKeyPattern = new(
        @"-----BEGIN [A-Z ]*PRIVATE KEY-----",
        RegexOptions.Compiled);

    private static readonly Regex TokenPattern = new(
        @"\b(?:sk-[A-Za-z0-9_-]{16,}|xox[baprs]-[A-Za-z0-9-]{8,}|ghp_[A-Za-z0-9]{20,}|AKIA[0-9A-Z]{16}|AIza[0-9A-Za-z_-]{20,}|github_pat_[A-Za-z0-9_]{20,}|glpat-[A-Za-z0-9_-]{16,})\b",
        RegexOptions.Compiled);

    private static readonly Regex JwtPattern = new(
        @"\beyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}\b",
        RegexOptions.Compiled);

    private static readonly Regex CredentialPattern = new(
        @"([""']?(?:api[_-]?key|apikey|secret|password|passwd|token|client[_-]?secret|access[_-]?key)[""']?\s*[:=]\s*(?:bearer\s+)?)(?:""[^""]*""|'[^']*'|[^""',\s}]{6,})",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SensitivePathPattern = new(
        @"(?:\.ssh\b|id_rsa\b|id_ed25519\b|id_dsa\b|\.aws[/\\]credentials\b|\.netrc\b|\.pgpass\b|credentials\.json\b)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex EmailPattern = new(
        @"\b[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}\b",
        RegexOptions.Compiled);

    private static readonly Regex CpfPattern = new(
        @"\b\d{3}\.?\d{3}\.?\d{3}-?\d{2}\b",
        RegexOptions.Compiled);

    private static readonly Regex CardPattern = new(
        @"\b(?:\d{4}[ -]?){3}\d{1,4}\b",
        RegexOptions.Compiled);

    private static readonly Regex InternationalPhonePattern = new(
        @"\+\d{1,3}[\s.-]?\d{2,4}[\s.-]?\d{3,4}[\s.-]?\d{3,4}\b",
        RegexOptions.Compiled);

    public static NebulaMemorySensitivity Classify(params string?[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value) && IsSensitive(value))
            {
                return NebulaMemorySensitivity.Sensitive;
            }
        }

        return NebulaMemorySensitivity.Normal;
    }

    public static bool IsSensitive(string text) =>
        PrivateKeyPattern.IsMatch(text)
        || TokenPattern.IsMatch(text)
        || JwtPattern.IsMatch(text)
        || CredentialPattern.IsMatch(text)
        || SensitivePathPattern.IsMatch(text)
        || EmailPattern.IsMatch(text)
        || CpfPattern.IsMatch(text)
        || CardPattern.IsMatch(text)
        || InternationalPhonePattern.IsMatch(text);
}
