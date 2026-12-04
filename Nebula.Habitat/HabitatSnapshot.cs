using Nebula.Core.Agent;
using Nebula.Core.Autonomy;
using Nebula.Core.Identity;

namespace Nebula.Habitat;

public sealed record HabitatNotificationView(
    Guid Id,
    string Kind,
    string Severity,
    string Title,
    string Message,
    DateTimeOffset CreatedAt,
    bool IsRead,
    Guid? ObjectiveId,
    Guid? JobId,
    Guid? RunId);

public sealed record HabitatRunView(
    Guid Id,
    string Status,
    string Prompt,
    DateTimeOffset StartedAt,
    DateTimeOffset? FinishedAt,
    bool IsCancelled);

public sealed record HabitatSnapshot(
    HabitatScene Scene,
    HabitatActivity Activity,
    IReadOnlyList<HabitatNotificationView> Notifications,
    IReadOnlyList<HabitatRunView> RecentRuns,
    string AvatarName,
    bool IsDayTime,
    DateTimeOffset GeneratedAt);

/// <summary>
/// Builds the Habitat read model from durable, real backend state. It never
/// invents activity: when no live heartbeat or active job/run exists, the avatar
/// is reported as offline/unknown.
/// </summary>
public sealed class HabitatSnapshotService(
    INebulaPresenceStore presenceStore,
    IAutonomyJobStore jobStore,
    IAgentRunStore runStore,
    IAutonomyNotificationStore notificationStore,
    INebulaObjectiveStore objectiveStore,
    TimeProvider? timeProvider = null)
{
    private static readonly HabitatScene Scene = HabitatSceneCatalog.Create();
    private static readonly TimeSpan FreshFor = NebulaPresenceSelector.DefaultFreshFor;

    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;

    public async Task<HabitatSnapshot> GetSnapshotAsync(
        string? userId,
        string? workspace,
        string? avatarName = null,
        CancellationToken cancellationToken = default)
    {
        var now = clock.GetUtcNow();
        var userKey = string.IsNullOrWhiteSpace(userId) ? "default" : userId.Trim();
        var workspaceKey = workspace?.Trim() ?? string.Empty;

        var presenceRecords = (await presenceStore.GetAllAsync(cancellationToken))
            .Where(record => ScopeMatches(record.Scope, userKey, workspaceKey))
            .ToList();
        var effectivePresence = NebulaPresenceSelector.Select(presenceRecords, now, FreshFor);

        var activeJobs = await jobStore.GetActiveAsync(userKey, cancellationToken);
        var activeJob = SelectActiveJob(activeJobs, workspaceKey);
        NebulaObjective? objective = null;
        AgentRun? run = null;
        if (activeJob is not null)
        {
            objective = await objectiveStore.GetAsync(activeJob.ObjectiveId, cancellationToken);
            if (activeJob.RunId is { } runId)
            {
                run = await runStore.GetRunAsync(runId, cancellationToken);
            }
        }

        var activity = HabitatActivityMapper.Map(
            new HabitatActivityInput(effectivePresence, activeJob, objective, run, now));

        var notifications = (await notificationStore.GetRecentAsync(
                userKey,
                8,
                cancellationToken))
            .Select(notification => new HabitatNotificationView(
                notification.Id,
                notification.Kind.ToString(),
                notification.Severity.ToString(),
                notification.Title,
                notification.Message,
                notification.CreatedAt,
                notification.ReadAt is not null,
                notification.ObjectiveId,
                notification.JobId,
                notification.RunId))
            .ToList();

        var recentRuns = (await runStore.GetRunsAsync(5, cancellationToken))
            .Select(candidate => new HabitatRunView(
                candidate.Id,
                candidate.Status,
                candidate.Prompt,
                candidate.StartedAt,
                candidate.FinishedAt,
                candidate.IsCancelled))
            .ToList();

        var localNow = clock.GetLocalNow();
        return new HabitatSnapshot(
            Scene,
            activity,
            notifications,
            recentRuns,
            string.IsNullOrWhiteSpace(avatarName) ? "Nebula" : avatarName.Trim(),
            localNow.Hour is >= 7 and < 19,
            now);
    }

    private static bool ScopeMatches(
        NebulaPresenceScope scope,
        string userKey,
        string workspaceKey)
    {
        if (!string.Equals(scope.UserId, userKey, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return string.IsNullOrEmpty(workspaceKey)
            || string.IsNullOrEmpty(scope.Workspace)
            || string.Equals(scope.Workspace, workspaceKey, StringComparison.OrdinalIgnoreCase);
    }

    private static NebulaAutonomyJob? SelectActiveJob(
        IReadOnlyList<NebulaAutonomyJob> jobs,
        string workspaceKey)
    {
        return jobs
            .Where(job => string.IsNullOrEmpty(workspaceKey)
                || string.IsNullOrEmpty(job.Workspace)
                || string.Equals(job.Workspace, workspaceKey, StringComparison.OrdinalIgnoreCase))
            .OrderBy(job => StatusRank(job.Status))
            .ThenByDescending(job => job.HeartbeatAt ?? job.StartedAt ?? job.CreatedAt)
            .FirstOrDefault();
    }

    private static int StatusRank(NebulaAutonomyJobStatus status) => status switch
    {
        NebulaAutonomyJobStatus.WaitingApproval => 0,
        NebulaAutonomyJobStatus.Running => 1,
        NebulaAutonomyJobStatus.Leased => 2,
        NebulaAutonomyJobStatus.Queued => 3,
        NebulaAutonomyJobStatus.Paused => 4,
        _ => 5
    };
}
