using System.Text.RegularExpressions;

using Nebula.Core.Learning;

namespace Nebula.Services.Learning;

public sealed class NebulaKnowledgeEvaluator(
    IKnowledgeStore store,
    TimeProvider? timeProvider = null) : INebulaKnowledgeEvaluator
{
    public static readonly TimeSpan StalenessAge = TimeSpan.FromDays(90);

    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex Token = new(@"[\p{L}\p{N}]{2,}", RegexOptions.Compiled);

    private static readonly HashSet<string> NegativeMarkers = new(StringComparer.OrdinalIgnoreCase)
    {
        "nao", "nunca", "jamais", "never", "not", "no", "without", "sem"
    };

    private TimeProvider Clock => timeProvider ?? TimeProvider.System;

    public Task<NebulaKnowledgeEvaluationReport> EvaluateAsync(
        IReadOnlyList<KnowledgeLookupResult> items,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var now = Clock.GetUtcNow();
        var issues = new List<NebulaKnowledgeIssue>();
        foreach (var entry in items)
        {
            EvaluateItem(entry, now, issues);
        }

        DetectContradictions(items, issues);
        return Task.FromResult(new NebulaKnowledgeEvaluationReport(now, items.Count, issues));
    }

    public async Task<NebulaKnowledgeEvaluationReport> EvaluateRecentAsync(
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        var items = await store.FindDetailsAsync(
            string.Empty,
            minimumScore: 0,
            cancellationToken);
        var bounded = items
            .OrderByDescending(entry => entry.Item.LastSeenAt)
            .Take(Math.Clamp(limit, 1, 500))
            .ToList();
        return await EvaluateAsync(bounded, cancellationToken);
    }

    private static void EvaluateItem(
        KnowledgeLookupResult entry,
        DateTimeOffset now,
        List<NebulaKnowledgeIssue> issues)
    {
        var item = entry.Item;
        var hasSource = entry.Sources.Count > 0
            || !string.IsNullOrWhiteSpace(item.SourceUrl);
        if (!hasSource)
        {
            issues.Add(new NebulaKnowledgeIssue(
                item.Id,
                item.Title,
                NebulaKnowledgeIssueKind.MissingSource,
                NebulaKnowledgeIssueSeverity.Warning,
                "Item de conhecimento sem fonte registrada."));
        }

        if (now - item.LastSeenAt > StalenessAge)
        {
            issues.Add(new NebulaKnowledgeIssue(
                item.Id,
                item.Title,
                NebulaKnowledgeIssueKind.Stale,
                item.IsValidated
                    ? NebulaKnowledgeIssueSeverity.Critical
                    : NebulaKnowledgeIssueSeverity.Warning,
                $"Conhecimento sem atualizacao desde {item.LastSeenAt:yyyy-MM-dd}."));
        }

        if (item.ConfidenceScore < 0.5 || item.FinalScore < 0.5)
        {
            issues.Add(new NebulaKnowledgeIssue(
                item.Id,
                item.Title,
                NebulaKnowledgeIssueKind.LowConfidence,
                NebulaKnowledgeIssueSeverity.Warning,
                $"Confianca baixa (confianca {item.ConfidenceScore:0.00}, score final {item.FinalScore:0.00})."));
        }

        foreach (var fact in entry.Facts)
        {
            if (string.IsNullOrWhiteSpace(fact.SourceUrl)
                && (fact.ClaimKind == NebulaClaimKind.ConfirmedFact
                    || fact.ClaimKind == NebulaClaimKind.Inference))
            {
                issues.Add(new NebulaKnowledgeIssue(
                    item.Id,
                    item.Title,
                    NebulaKnowledgeIssueKind.UnsupportedClaim,
                    NebulaKnowledgeIssueSeverity.Warning,
                    $"Afirmacao '{Trim(fact.Fact)}' marcada como {fact.ClaimKind} sem fonte."));
            }
        }
    }

    private static void DetectContradictions(
        IReadOnlyList<KnowledgeLookupResult> items,
        List<NebulaKnowledgeIssue> issues)
    {
        foreach (var group in items.GroupBy(entry =>
                     Normalize(entry.Item.Topic).Length > 0
                         ? Normalize(entry.Item.Topic)
                         : Normalize(entry.Item.Title)))
        {
            var facts = group
                .SelectMany(entry => entry.Facts.Select(fact => (entry, fact)))
                .Where(value => !string.IsNullOrWhiteSpace(value.fact.Fact))
                .ToList();
            for (var left = 0; left < facts.Count; left++)
            {
                for (var right = left + 1; right < facts.Count; right++)
                {
                    if (!StatementsConflict(facts[left].fact.Fact, facts[right].fact.Fact))
                    {
                        continue;
                    }

                    issues.Add(new NebulaKnowledgeIssue(
                        facts[left].entry.Item.Id,
                        facts[left].entry.Item.Title,
                        NebulaKnowledgeIssueKind.Contradiction,
                        NebulaKnowledgeIssueSeverity.Critical,
                        $"Possivel contradicao entre '{Trim(facts[left].fact.Fact)}' e '{Trim(facts[right].fact.Fact)}'."));
                    issues.Add(new NebulaKnowledgeIssue(
                        facts[right].entry.Item.Id,
                        facts[right].entry.Item.Title,
                        NebulaKnowledgeIssueKind.Contradiction,
                        NebulaKnowledgeIssueSeverity.Critical,
                        $"Possivel contradicao entre '{Trim(facts[right].fact.Fact)}' e '{Trim(facts[left].fact.Fact)}'."));
                }
            }
        }
    }

    private static bool StatementsConflict(string left, string right)
    {
        var leftTokens = Tokens(left);
        var rightTokens = Tokens(right);
        if (leftTokens.Count == 0 || rightTokens.Count == 0)
        {
            return false;
        }

        var overlap = leftTokens.Intersect(rightTokens).Count();
        var similarity = (double)overlap / Math.Max(leftTokens.Count, rightTokens.Count);
        if (similarity < 0.6)
        {
            return false;
        }

        var leftNegative = leftTokens.Any(NegativeMarkers.Contains);
        var rightNegative = rightTokens.Any(NegativeMarkers.Contains);
        return leftNegative != rightNegative;
    }

    private static HashSet<string> Tokens(string text) =>
        Token.Matches(Normalize(text)).Select(match => match.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static string Normalize(string text) =>
        Whitespace.Replace((text ?? string.Empty).Trim().ToLowerInvariant(), " ");

    private static string Trim(string text) =>
        text.Length <= 120 ? text : text[..120] + "...";
}
