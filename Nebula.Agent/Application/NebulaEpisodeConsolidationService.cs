using System.Text.RegularExpressions;
using Nebula.Core.Identity;

namespace Nebula.Agent.Application;

public sealed record NebulaEpisodeSimilarityGroup(
    IReadOnlyList<NebulaAutobiographicalEpisode> Episodes,
    double Similarity,
    string Reason);

public sealed record NebulaEpisodeConflict(
    NebulaAutobiographicalEpisode First,
    NebulaAutobiographicalEpisode Second,
    double ObjectiveSimilarity,
    string Reason);

public sealed record NebulaEpisodeConsolidationReport(
    IReadOnlyList<NebulaEpisodeSimilarityGroup> SimilarGroups,
    IReadOnlyList<NebulaEpisodeConflict> PotentialConflicts,
    int EpisodesAnalyzed);

/// <summary>Deterministic review aid; it never merges, confirms, or deletes memory.</summary>
public sealed class NebulaEpisodeConsolidationService(INebulaEpisodeStore episodeStore)
{
    private static readonly Regex TokenPattern = new(@"[\p{L}\p{N}]{2,}", RegexOptions.Compiled);
    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "ao", "as", "com", "da", "das", "de", "do", "dos", "e", "em", "na", "nas", "no", "nos", "o", "os", "para", "por", "um", "uma",
        "the", "and", "for", "from", "into", "of", "the", "to", "was", "were", "with"
    };
    private static readonly string[] PositiveSignals =
    ["passed", "success", "successful", "successfully", "completed", "worked", "resolved", "validado", "funcionou", "concluido", "concluida", "concluído", "concluída", "sucesso", "resolvido"];
    private static readonly string[] NegativeSignals =
    ["failed", "failure", "fail", "error", "blocked", "not", "never", "nao", "não", "falhou", "falha", "erro", "bloqueado", "rejeitado", "inconclusivo"];

    public async Task<NebulaEpisodeConsolidationReport> AnalyzeAsync(
        string userId,
        string workspace,
        int limit = 200,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(workspace))
        {
            return new([], [], 0);
        }

        var episodes = await episodeStore.GetRecentAsync(userId, workspace: workspace,
            limit: Math.Clamp(limit, 1, 500), cancellationToken: cancellationToken);
        var groups = BuildDuplicateGroups(episodes);
        var conflicts = BuildPotentialConflicts(episodes);
        return new(groups, conflicts, episodes.Count);
    }

    /// <summary>
    /// Compares one episode against recent episodes in its workspace. Used after recording a new
    /// episode so conflicting proposals can be gated without a full workspace rescan.
    /// </summary>
    public async Task<NebulaEpisodeConsolidationReport> AnalyzeEpisodeAsync(
        string userId,
        Guid episodeId,
        int limit = 200,
        CancellationToken cancellationToken = default)
    {
        var episode = await episodeStore.GetAsync(userId, episodeId, cancellationToken);
        if (episode is null)
        {
            return new([], [], 0);
        }

        var recent = await episodeStore.GetRecentAsync(userId, workspace: episode.Workspace,
            limit: Math.Clamp(limit, 1, 500), cancellationToken: cancellationToken);
        var candidates = recent.Where(item => item.Id != episode.Id).Prepend(episode).ToList();
        var groups = BuildDuplicateGroups(candidates)
            .Where(group => group.Episodes.Any(item => item.Id == episode.Id))
            .ToList();
        var conflicts = BuildPotentialConflicts(candidates)
            .Where(conflict => conflict.First.Id == episode.Id || conflict.Second.Id == episode.Id)
            .ToList();
        return new(groups, conflicts, candidates.Count);
    }

    /// <summary>Returns the ids of every episode currently participating in a detected conflict.</summary>
    public async Task<HashSet<Guid>> GetConflictingEpisodeIdsAsync(
        string userId,
        string workspace,
        CancellationToken cancellationToken = default)
    {
        var report = await AnalyzeAsync(userId, workspace, cancellationToken: cancellationToken);
        return report.PotentialConflicts
            .SelectMany(conflict => new[] { conflict.First.Id, conflict.Second.Id })
            .ToHashSet();
    }

    private static IReadOnlyList<NebulaEpisodeSimilarityGroup> BuildDuplicateGroups(
        IReadOnlyList<NebulaAutobiographicalEpisode> episodes)
    {
        var parents = Enumerable.Range(0, episodes.Count).ToArray();
        var scores = new List<(int Left, int Right, double Score)>();
        for (var left = 0; left < episodes.Count; left++)
        {
            for (var right = left + 1; right < episodes.Count; right++)
            {
                var leftPolarity = Polarity(episodes[left].Outcome);
                var rightPolarity = Polarity(episodes[right].Outcome);
                if (leftPolarity != 0 && rightPolarity != 0 && leftPolarity != rightPolarity)
                {
                    continue;
                }

                var objectiveScore = Similarity(episodes[left].Objective, episodes[right].Objective);
                var outcomeScore = Similarity(episodes[left].Outcome, episodes[right].Outcome);
                var score = objectiveScore * 0.55 + outcomeScore * 0.45;
                if (score >= 0.68 && objectiveScore >= 0.5 && outcomeScore >= 0.45)
                {
                    Union(parents, left, right);
                    scores.Add((left, right, score));
                }
            }
        }

        return scores.GroupBy(edge => Find(parents, edge.Left))
            .Where(group => group.SelectMany(edge => new[] { edge.Left, edge.Right }).Distinct().Count() > 1)
            .Select(group =>
            {
                var indexes = group.SelectMany(edge => new[] { edge.Left, edge.Right }).Distinct().ToArray();
                var members = indexes.Select(index => episodes[index]).ToList();
                return new NebulaEpisodeSimilarityGroup(members, group.Average(edge => edge.Score),
                    "Objetivo e resultado apresentam sobreposicao textual alta; confirme se descrevem a mesma experiencia antes de consolidar.");
            })
            .OrderByDescending(group => group.Similarity)
            .ToList();
    }

    private static IReadOnlyList<NebulaEpisodeConflict> BuildPotentialConflicts(
        IReadOnlyList<NebulaAutobiographicalEpisode> episodes)
    {
        var conflicts = new List<NebulaEpisodeConflict>();
        var reportedObjectives = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var left = 0; left < episodes.Count; left++)
        {
            for (var right = left + 1; right < episodes.Count; right++)
            {
                var first = episodes[left];
                var second = episodes[right];
                if (first.Id == second.Id)
                {
                    continue;
                }

                var objectiveSimilarity = Similarity(first.Objective, second.Objective);
                if (objectiveSimilarity < 0.68)
                {
                    continue;
                }

                var firstPolarity = Polarity(first.Outcome);
                var secondPolarity = Polarity(second.Outcome);
                if (firstPolarity == 0 || secondPolarity == 0 || firstPolarity == secondPolarity)
                {
                    continue;
                }

                var objectiveKey = CanonicalTokens(first.Objective);
                if (!reportedObjectives.Add(objectiveKey))
                {
                    continue;
                }

                conflicts.Add(new NebulaEpisodeConflict(first, second, objectiveSimilarity,
                    "O objetivo parece semelhante, mas os resultados contêm sinais de sucesso e falha. Isto é apenas um alerta lexical e exige revisão humana."));
            }
        }

        return conflicts.OrderByDescending(conflict => conflict.ObjectiveSimilarity).Take(50).ToList();
    }

    private static int Polarity(string value)
    {
        var tokens = TokenPattern.Matches(value).Select(match => match.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var positive = PositiveSignals.Any(tokens.Contains);
        var negative = NegativeSignals.Any(tokens.Contains);
        return positive == negative ? 0 : positive ? 1 : -1;
    }

    private static string CanonicalTokens(string value) => string.Join(' ', TokenPattern.Matches(value)
        .Select(match => match.Value)
        .Where(token => !StopWords.Contains(token))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(token => token, StringComparer.OrdinalIgnoreCase));

    private static double Similarity(string left, string right)
    {
        var leftTokens = TokenPattern.Matches(left).Select(match => match.Value)
            .Where(token => !StopWords.Contains(token)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var rightTokens = TokenPattern.Matches(right).Select(match => match.Value)
            .Where(token => !StopWords.Contains(token)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (leftTokens.Count == 0 || rightTokens.Count == 0)
        {
            return 0;
        }

        return leftTokens.Intersect(rightTokens, StringComparer.OrdinalIgnoreCase).Count()
            / (double)leftTokens.Union(rightTokens, StringComparer.OrdinalIgnoreCase).Count();
    }

    private static int Find(int[] parents, int item)
    {
        if (parents[item] != item)
        {
            parents[item] = Find(parents, parents[item]);
        }

        return parents[item];
    }

    private static void Union(int[] parents, int left, int right)
    {
        var leftRoot = Find(parents, left);
        var rightRoot = Find(parents, right);
        if (leftRoot != rightRoot)
        {
            parents[rightRoot] = leftRoot;
        }
    }
}
