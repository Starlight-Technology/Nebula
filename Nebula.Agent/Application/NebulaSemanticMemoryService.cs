using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Nebula.Core.Identity;

namespace Nebula.Agent.Application;

public sealed record NebulaSemanticRecall(
    NebulaSemanticMemoryFact Fact,
    double Score,
    string Explanation);

/// <summary>Converts episode outcomes into review-only claims; recall requires recent operator confirmation.</summary>
public sealed class NebulaSemanticMemoryService(
    INebulaSemanticMemoryStore store,
    INebulaEpisodeStore episodeStore,
    NebulaEpisodeConsolidationService? consolidationService = null)
{
    public static readonly TimeSpan RevalidationAge = TimeSpan.FromDays(90);

    private static readonly Regex WhitespacePattern = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex TokenPattern = new(@"[\p{L}\p{N}]{2,}", RegexOptions.Compiled);

    private NebulaEpisodeConsolidationService Consolidation =>
        consolidationService ?? new NebulaEpisodeConsolidationService(episodeStore);

    public async Task<NebulaSemanticMemoryFact?> ProposeFromEpisodeAsync(
        string userId,
        Guid episodeId,
        CancellationToken cancellationToken = default)
    {
        var episode = await episodeStore.GetAsync(userId, episodeId, cancellationToken);
        if (episode is null || string.IsNullOrWhiteSpace(episode.Outcome)
            || episode.Outcome.Equals("Sem detalhes registrados.", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var statement = WhitespacePattern.Replace(episode.Outcome.Trim(), " ");
        var scope = $"workspace:{episode.Workspace}";
        var keyInput = $"{scope}\n{statement.ToLowerInvariant()}";
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(keyInput))).ToLowerInvariant();
        var proposal = new NebulaSemanticMemoryFact(
            Guid.NewGuid(),
            userId,
            scope,
            key,
            statement.Length > 2000 ? statement[..2000] : statement,
            episode.Id,
            episode.Provenance,
            episode.Confidence,
            NebulaSemanticMemoryStatus.Proposed,
            DateTimeOffset.UtcNow,
            null,
            NebulaSemanticMemoryKind.Observed,
            NebulaMemorySensitivityClassifier.Classify(episode.Objective, episode.Outcome, episode.Observation),
            [episode.Id]);
        return await store.SaveProposalIfAbsentAsync(proposal, cancellationToken);
    }

    /// <summary>
    /// Builds one review-only synthesized claim per consistent similarity group. Synthesis is
    /// deterministic and never confirms or merges the underlying episodes.
    /// </summary>
    public async Task<IReadOnlyList<NebulaSemanticMemoryFact>> ProposeSynthesizedAsync(
        string userId,
        string workspace,
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(workspace))
        {
            return [];
        }

        var report = await Consolidation.AnalyzeAsync(userId, workspace,
            Math.Clamp(limit, 1, 200), cancellationToken);
        var proposals = new List<NebulaSemanticMemoryFact>();
        foreach (var group in report.SimilarGroups.Take(Math.Clamp(limit, 1, 100)))
        {
            var sourceIds = group.Episodes.Select(episode => episode.Id).Distinct().Take(100).ToList();
            if (sourceIds.Count < 2)
            {
                continue;
            }

            var canonical = group.Episodes
                .Select(episode => WhitespacePattern.Replace(episode.Outcome.Trim(), " "))
                .Where(statement => statement.Length > 0)
                .GroupBy(statement => statement, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(bucket => bucket.Count())
                .ThenByDescending(bucket => bucket.Key.Length)
                .Select(bucket => bucket.Key)
                .FirstOrDefault();
            if (string.IsNullOrWhiteSpace(canonical))
            {
                continue;
            }

            var statement = $"{canonical} (consolidado de {group.Episodes.Count} episódios)";
            var representative = group.Episodes.OrderByDescending(episode => episode.OccurredAt).First();
            var scope = $"workspace:{workspace}";
            var keyInput = $"{scope}\n{string.Join(' ', TokenPattern.Matches(canonical)
                .Select(match => match.Value.ToLowerInvariant())
                .Distinct()
                .OrderBy(token => token, StringComparer.Ordinal))}";
            var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(keyInput))).ToLowerInvariant();
            var confidence = Math.Clamp(group.Episodes.Average(episode => episode.Confidence), 0, 1);
            var sensitivity = NebulaMemorySensitivityClassifier.Classify(
                [.. group.Episodes.Select(episode => episode.Outcome)]);
            var proposal = new NebulaSemanticMemoryFact(
                Guid.NewGuid(),
                userId,
                scope,
                key,
                statement.Length > 2000 ? statement[..2000] : statement,
                representative.Id,
                $"consolidated-episodes:{sourceIds.Count}",
                confidence,
                NebulaSemanticMemoryStatus.Proposed,
                DateTimeOffset.UtcNow,
                null,
                NebulaSemanticMemoryKind.Synthesized,
                sensitivity,
                sourceIds);
            proposals.Add(await store.SaveProposalIfAbsentAsync(proposal, cancellationToken));
        }

        return proposals;
    }

    public async Task<IReadOnlyList<NebulaSemanticMemoryFact>> GetProposalsAsync(
        string userId,
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        var proposed = await store.GetRecentAsync(userId, NebulaSemanticMemoryStatus.Proposed,
            limit: limit, cancellationToken: cancellationToken);
        var needsRevalidation = await store.GetRecentAsync(userId, NebulaSemanticMemoryStatus.NeedsRevalidation,
            limit: limit, cancellationToken: cancellationToken);
        var conflicted = await store.GetRecentAsync(userId, NebulaSemanticMemoryStatus.Conflicted,
            limit: limit, cancellationToken: cancellationToken);
        return proposed.Concat(needsRevalidation).Concat(conflicted)
            .OrderByDescending(fact => fact.CreatedAt)
            .Take(Math.Clamp(limit, 1, 500))
            .ToList();
    }

    /// <summary>
    /// Confirms a proposal unless its source episodes are still part of a detected
    /// success/failure conflict; conflicting proposals are moved to <see cref="NebulaSemanticMemoryStatus.Conflicted"/>.
    /// </summary>
    public async Task<NebulaSemanticMemoryFact?> ConfirmAsync(
        string userId,
        Guid factId,
        CancellationToken cancellationToken = default)
    {
        var fact = await store.GetAsync(userId, factId, cancellationToken);
        if (fact is null)
        {
            return null;
        }

        if (await IsConflictedAsync(userId, fact, cancellationToken))
        {
            return await store.SetStatusAsync(userId, factId, NebulaSemanticMemoryStatus.Conflicted,
                cancellationToken: cancellationToken);
        }

        return await store.SetStatusAsync(userId, factId, NebulaSemanticMemoryStatus.Confirmed,
            DateTimeOffset.UtcNow, cancellationToken);
    }

    /// <summary>
    /// Re-evaluates a conflicted proposal after the operator reviewed it. It only confirms when
    /// the detected conflict no longer applies; otherwise it stays conflicted.
    /// </summary>
    public async Task<NebulaSemanticMemoryFact?> ResolveConflictedAsync(
        string userId,
        Guid factId,
        bool confirm,
        CancellationToken cancellationToken = default)
    {
        var fact = await store.GetAsync(userId, factId, cancellationToken);
        if (fact is null)
        {
            return null;
        }

        if (confirm && await IsConflictedAsync(userId, fact, cancellationToken))
        {
            return await store.SetStatusAsync(userId, factId, NebulaSemanticMemoryStatus.Conflicted,
                cancellationToken: cancellationToken);
        }

        return await store.SetStatusAsync(userId, factId,
            confirm ? NebulaSemanticMemoryStatus.Confirmed : NebulaSemanticMemoryStatus.Rejected,
            confirm ? DateTimeOffset.UtcNow : null, cancellationToken);
    }

    public Task<NebulaSemanticMemoryFact?> RejectAsync(
        string userId,
        Guid factId,
        CancellationToken cancellationToken = default) =>
        store.SetStatusAsync(userId, factId, NebulaSemanticMemoryStatus.Rejected,
            cancellationToken: cancellationToken);

    /// <summary>Flags a proposal whose source episodes are part of a detected conflict.</summary>
    public Task<NebulaSemanticMemoryFact?> MarkConflictedAsync(
        string userId,
        Guid factId,
        CancellationToken cancellationToken = default) =>
        store.SetStatusAsync(userId, factId, NebulaSemanticMemoryStatus.Conflicted,
            cancellationToken: cancellationToken);

    private async Task<bool> IsConflictedAsync(
        string userId,
        NebulaSemanticMemoryFact fact,
        CancellationToken cancellationToken)
    {
        if (!fact.Scope.StartsWith("workspace:", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var workspace = fact.Scope["workspace:".Length..];
        if (string.IsNullOrWhiteSpace(workspace))
        {
            return false;
        }

        var conflictingEpisodeIds = await Consolidation.GetConflictingEpisodeIdsAsync(
            userId, workspace, cancellationToken);
        return conflictingEpisodeIds.Count > 0
            && fact.EffectiveSourceEpisodeIds.Any(conflictingEpisodeIds.Contains);
    }

    public async Task<IReadOnlyList<NebulaSemanticRecall>> SearchConfirmedAsync(
        string userId,
        string query,
        string workspace,
        int limit = 5,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(query)
            || string.IsNullOrWhiteSpace(workspace))
        {
            return [];
        }

        var tokens = TokenPattern.Matches(query).Select(match => match.Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (tokens.Count == 0)
        {
            return [];
        }

        var scope = $"workspace:{workspace}";
        var facts = await store.GetRecentAsync(userId, NebulaSemanticMemoryStatus.Confirmed,
            scope, 200, cancellationToken);
        var now = DateTimeOffset.UtcNow;
        foreach (var stale in facts.Where(fact => fact.Sensitivity != NebulaMemorySensitivity.Sensitive
            && !fact.IsAvailableForRecall(now, RevalidationAge)))
        {
            await store.SetStatusAsync(userId, stale.Id, NebulaSemanticMemoryStatus.NeedsRevalidation,
                cancellationToken: cancellationToken);
        }

        return facts
            .Where(fact => fact.IsAvailableForRecall(now, RevalidationAge))
            .Select(fact =>
            {
                var matched = TokenPattern.Matches(fact.Statement).Select(match => match.Value)
                    .Where(tokens.Contains)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                var relevance = matched.Count / (double)tokens.Count;
                var recency = Math.Exp(-Math.Max(0, (now - fact.LastValidatedAt!.Value).TotalDays) / 90d);
                var score = Math.Clamp(0.65 * relevance + 0.2 * fact.Confidence + 0.15 * recency, 0, 1);
                return (Fact: fact, Score: score, Matched: matched);
            })
            .Where(result => result.Matched.Count > 0)
            .OrderByDescending(result => result.Score)
            .ThenByDescending(result => result.Fact.LastValidatedAt)
            .Take(Math.Clamp(limit, 1, 20))
            .Select(result => new NebulaSemanticRecall(
                result.Fact,
                result.Score,
                $"confirmado em {result.Fact.LastValidatedAt:O}; tipo: {result.Fact.Kind}; termos: {string.Join(", ", result.Matched)}; fontes: {string.Join(", ", result.Fact.EffectiveSourceEpisodeIds)}; proveniencia: {result.Fact.Provenance}"))
            .ToList();
    }

    public static string BuildPromptContext(IReadOnlyList<NebulaSemanticRecall> recalls)
    {
        var safeRecalls = recalls
            .Where(recall => recall.Fact.Sensitivity != NebulaMemorySensitivity.Sensitive)
            .ToList();
        if (safeRecalls.Count == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder("Operator-confirmed semantic memory for this workspace:");
        foreach (var recall in safeRecalls)
        {
            builder.AppendLine();
            builder.AppendLine($"- {recall.Fact.Statement}");
            builder.AppendLine($"  Why recalled: {recall.Explanation}; confidence: {recall.Fact.Confidence:F2}; kind: {recall.Fact.Kind}; source episodes: {string.Join(", ", recall.Fact.EffectiveSourceEpisodeIds.Select(id => id.ToString("N")))}");
        }

        return builder.ToString().Trim();
    }
}
