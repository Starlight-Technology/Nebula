using System.Text;
using System.Text.RegularExpressions;
using Nebula.Core.Identity;

namespace Nebula.Agent.Application;

public sealed record NebulaEpisodeRecall(
    NebulaAutobiographicalEpisode Episode,
    double Score,
    IReadOnlyList<string> Reasons);

/// <summary>Retrieves prior episodes only from the current user's conversation or workspace.</summary>
public sealed class NebulaEpisodeRecallService(INebulaEpisodeStore store)
{
    private static readonly Regex TokenPattern = new(@"[\p{L}\p{N}]{2,}", RegexOptions.Compiled);
    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "as", "com", "da", "das", "de", "do", "dos", "e", "em", "na", "nas", "no", "nos", "o", "os",
        "para", "por", "que", "um", "uma", "the", "and", "for", "from", "how", "into", "that", "this", "was", "were", "with"
    };

    public async Task<IReadOnlyList<NebulaEpisodeRecall>> SearchAsync(
        string userId,
        string query,
        Guid conversationId,
        string workspace,
        int limit = 5,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(query)
            || conversationId == Guid.Empty || string.IsNullOrWhiteSpace(workspace))
        {
            return [];
        }

        var terms = TokenPattern.Matches(query)
            .Select(match => match.Value)
            .Where(term => !StopWords.Contains(term))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(30)
            .ToArray();
        if (terms.Length == 0)
        {
            return [];
        }

        var conversationEpisodes = await store.GetRecentAsync(
            userId, conversationId: conversationId, limit: 200, cancellationToken: cancellationToken);
        var workspaceEpisodes = await store.GetRecentAsync(
            userId, workspace: workspace, limit: 200, cancellationToken: cancellationToken);
        var now = DateTimeOffset.UtcNow;
        return conversationEpisodes.Concat(workspaceEpisodes)
            .DistinctBy(episode => episode.Id)
            .Select(episode => Rank(episode, terms, conversationId, workspace, now))
            .Where(result => result is not null)
            .Select(result => result!)
            .OrderByDescending(result => result.Score)
            .ThenByDescending(result => result.Episode.OccurredAt)
            .Take(Math.Clamp(limit, 1, 20))
            .ToList();
    }

    public static string BuildPromptContext(IReadOnlyList<NebulaEpisodeRecall> episodes)
    {
        if (episodes.Count == 0)
        {
            return string.Empty;
        }

        var output = new StringBuilder("Relevant past episodes (historical evidence; verify against the current workspace):");
        foreach (var recall in episodes)
        {
            var episode = recall.Episode;
            output.AppendLine();
            output.AppendLine($"- Objective: {episode.Objective}");
            output.AppendLine($"  Action: {episode.Action}");
            output.AppendLine($"  Observation: {episode.Observation}");
            output.AppendLine($"  Outcome: {episode.Outcome}");
            output.AppendLine($"  When: {episode.OccurredAt:O}; confidence: {episode.Confidence:F2}; source: {episode.Provenance}");
            output.AppendLine($"  Why this episode matched: {string.Join("; ", recall.Reasons)}");
            if (episode.Evidence.Count > 0)
            {
                output.AppendLine($"  Evidence references: {string.Join(", ", episode.Evidence.Take(5))}");
            }
        }

        return output.ToString().Trim();
    }

    private static NebulaEpisodeRecall? Rank(
        NebulaAutobiographicalEpisode episode,
        IReadOnlyList<string> terms,
        Guid conversationId,
        string workspace,
        DateTimeOffset now)
    {
        var sameConversation = episode.ConversationId == conversationId;
        var sameWorkspace = PathEquals(episode.Workspace, workspace);
        if (!sameConversation && !sameWorkspace)
        {
            return null;
        }

        var objective = TokenSet(episode.Objective);
        var action = TokenSet(episode.Action);
        var observation = TokenSet(episode.Observation);
        var outcome = TokenSet(episode.Outcome);
        var matched = new List<string>();
        var totalWeight = 0d;
        var matchedWeight = 0d;
        foreach (var term in terms)
        {
            totalWeight += 1;
            if (objective.Contains(term))
            {
                matchedWeight += 1.5;
                matched.Add(term);
            }
            else if (action.Contains(term) || observation.Contains(term) || outcome.Contains(term))
            {
                matchedWeight += 1;
                matched.Add(term);
            }
        }

        var lexical = Math.Min(1, matchedWeight / totalWeight);
        if (lexical == 0)
        {
            return null;
        }

        var ageDays = Math.Max(0, (now - episode.OccurredAt).TotalDays);
        var recency = Math.Exp(-ageDays / 90d);
        var scopeBoost = sameConversation ? 0.08 : 0.04;
        var score = Math.Clamp(
            0.52 * lexical + 0.20 * episode.Confidence + 0.20 * recency + scopeBoost,
            0,
            1);
        var reasons = new List<string>
        {
            $"termos correspondentes: {string.Join(", ", matched.Distinct(StringComparer.OrdinalIgnoreCase))}",
            sameConversation ? "mesma conversa" : "mesmo workspace",
            $"recencia: {ageDays:F0} dias",
            $"confianca registrada: {episode.Confidence:F2}"
        };
        return new NebulaEpisodeRecall(episode, score, reasons);
    }

    private static HashSet<string> TokenSet(string value) =>
        TokenPattern.Matches(value).Select(match => match.Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static bool PathEquals(string left, string right) =>
        string.Equals(left, right, Path.DirectorySeparatorChar == '\\'
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal);
}
