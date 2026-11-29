using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Nebula.Core.Identity;

namespace Nebula.Agent.Application;

public sealed record NebulaProcedureRecall(NebulaProceduralMemory Procedure, double Score, string Explanation);

/// <summary>Turns completed, evidenced episodes into review-only playbooks.</summary>
public sealed class NebulaProceduralMemoryService(
    INebulaProceduralMemoryStore store,
    INebulaEpisodeStore episodeStore)
{
    public static readonly TimeSpan RevalidationAge = TimeSpan.FromDays(90);
    private static readonly Regex Tokens = new(@"[\p{L}\p{N}]{2,}", RegexOptions.Compiled);
    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.Compiled);

    public async Task<NebulaProceduralMemory?> ProposeFromEpisodeAsync(
        string userId,
        Guid episodeId,
        CancellationToken cancellationToken = default)
    {
        var episode = await episodeStore.GetAsync(userId, episodeId, cancellationToken);
        if (episode is null || episode.Evidence.Count == 0
            || episode.Action == "Tarefa concluida sem comando registrado.")
        {
            return null;
        }

        var steps = episode.Action.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(step => !string.IsNullOrWhiteSpace(step))
            .Select(step => step.Length > 1000 ? step[..1000] : step)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(20)
            .ToList();
        if (steps.Count == 0)
        {
            return null;
        }

        var objective = Whitespace.Replace(episode.Objective.Trim(), " ");
        var keyContent = $"{episode.Workspace}\n{objective}\n{string.Join("\n", steps)}".ToLowerInvariant();
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(keyContent))).ToLowerInvariant();
        var proposal = new NebulaProceduralMemory(
            Guid.NewGuid(),
            userId,
            episode.Workspace,
            key,
            objective.Length > 256 ? objective[..256] : objective,
            ["Workspace must match the playbook's recorded workspace.",
             $"Task objective: {(objective.Length > 490 ? objective[..490] : objective)}"],
            steps,
            NebulaProcedureRisk.Unassessed,
            ["This playbook comes from one completed run; verify that the current environment still matches.",
             "Each action must pass current safety policy and approval checks; this memory never grants execution permission."],
            1,
            [episode.Id],
            episode.Evidence.Take(100).ToList(),
            episode.Confidence,
            NebulaProceduralMemoryStatus.Proposed,
            DateTimeOffset.UtcNow,
            null,
            NebulaMemorySensitivityClassifier.Classify(
                episode.Objective, episode.Action, episode.Observation, episode.Outcome));
        return await store.SaveProposalIfAbsentAsync(proposal, cancellationToken);
    }

    public async Task<IReadOnlyList<NebulaProceduralMemory>> GetReviewQueueAsync(
        string userId,
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        var proposed = await store.GetRecentAsync(userId, status: NebulaProceduralMemoryStatus.Proposed,
            limit: limit, cancellationToken: cancellationToken);
        var stale = await store.GetRecentAsync(userId, status: NebulaProceduralMemoryStatus.NeedsRevalidation,
            limit: limit, cancellationToken: cancellationToken);
        return proposed.Concat(stale).OrderByDescending(item => item.CreatedAt)
            .Take(Math.Clamp(limit, 1, 500)).ToList();
    }

    public Task<NebulaProceduralMemory?> ConfirmAsync(
        string userId,
        Guid procedureId,
        CancellationToken cancellationToken = default) =>
        store.SetStatusAsync(userId, procedureId, NebulaProceduralMemoryStatus.Confirmed,
            DateTimeOffset.UtcNow, cancellationToken);

    public Task<NebulaProceduralMemory?> RejectAsync(
        string userId,
        Guid procedureId,
        CancellationToken cancellationToken = default) =>
        store.SetStatusAsync(userId, procedureId, NebulaProceduralMemoryStatus.Rejected,
            cancellationToken: cancellationToken);

    public async Task<IReadOnlyList<NebulaProcedureRecall>> SearchConfirmedAsync(
        string userId,
        string query,
        string workspace,
        int limit = 3,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(query)
            || string.IsNullOrWhiteSpace(workspace))
        {
            return [];
        }

        var queryTokens = Tokens.Matches(query).Select(match => match.Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (queryTokens.Count == 0)
        {
            return [];
        }

        var procedures = await store.GetRecentAsync(userId, workspace,
            NebulaProceduralMemoryStatus.Confirmed, 200, cancellationToken);
        var now = DateTimeOffset.UtcNow;
        foreach (var stale in procedures.Where(item => item.Sensitivity != NebulaMemorySensitivity.Sensitive
            && !item.IsAvailableForRecall(now, RevalidationAge)))
        {
            await store.SetStatusAsync(userId, stale.Id, NebulaProceduralMemoryStatus.NeedsRevalidation,
                cancellationToken: cancellationToken);
        }

        return procedures.Where(item => item.IsAvailableForRecall(now, RevalidationAge))
            .Select(item =>
            {
                var content = string.Join(' ', new[] { item.Name }.Concat(item.Preconditions).Concat(item.Steps));
                var matched = Tokens.Matches(content).Select(match => match.Value)
                    .Where(queryTokens.Contains).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                var relevance = matched.Count / (double)queryTokens.Count;
                var recency = Math.Exp(-Math.Max(0, (now - item.LastValidatedAt!.Value).TotalDays) / 90d);
                var score = Math.Clamp(0.7 * relevance + 0.2 * item.Confidence + 0.1 * recency, 0, 1);
                return (Procedure: item, Score: score, Matched: matched);
            })
            .Where(result => result.Matched.Count > 0)
            .OrderByDescending(result => result.Score)
            .ThenByDescending(result => result.Procedure.LastValidatedAt)
            .Take(Math.Clamp(limit, 1, 10))
            .Select(result => new NebulaProcedureRecall(result.Procedure, result.Score,
                $"termos: {string.Join(", ", result.Matched)}; confirmado em {result.Procedure.LastValidatedAt:O}; fontes: {string.Join(", ", result.Procedure.SourceEpisodeIds)}"))
            .ToList();
    }

    public static string BuildPromptContext(IReadOnlyList<NebulaProcedureRecall> recalls)
    {
        var safeRecalls = recalls
            .Where(recall => recall.Procedure.Sensitivity != NebulaMemorySensitivity.Sensitive)
            .ToList();
        if (safeRecalls.Count == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder("Operator-confirmed procedural playbooks for this workspace (guidance only; re-check current safety policy and approval for every action):");
        foreach (var recall in safeRecalls)
        {
            builder.AppendLine();
            builder.AppendLine($"- {recall.Procedure.Name} (v{recall.Procedure.Version}, risk={recall.Procedure.Risk}, confidence={recall.Procedure.Confidence:F2})");
            builder.AppendLine($"  Preconditions: {string.Join("; ", recall.Procedure.Preconditions)}");
            builder.AppendLine($"  Steps: {string.Join(" -> ", recall.Procedure.Steps)}");
            builder.AppendLine($"  Risk notes: {string.Join("; ", recall.Procedure.RiskNotes)}");
            builder.AppendLine($"  Evidence: {string.Join("; ", recall.Procedure.Evidence)}");
            builder.AppendLine($"  Why recalled: {recall.Explanation}");
        }

        return builder.ToString().Trim();
    }
}
