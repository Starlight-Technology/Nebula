using Nebula.Agent.Application;
using Nebula.Core.Autonomy;
using Nebula.Core.Configuration;
using Nebula.Core.Identity;
using Nebula.Services.Identity;

namespace Nebula.Autonomy;

public sealed class AutonomyControlService(
    NebulaObjectiveService objectiveService,
    INebulaObjectiveStore objectiveStore,
    IAutonomyJobStore jobStore,
    IAutonomySettingsStore settingsStore,
    IAutonomyNotificationStore notificationStore,
    IWatchSubscriptionStore watchStore,
    IAgentRunOrchestrator orchestrator,
    NebulaRuntimeSettings runtimeSettings,
    AutonomyOptions options)
{
    public string CurrentUserId =>
        string.IsNullOrWhiteSpace(runtimeSettings.UserId) ? options.UserId : runtimeSettings.UserId;

    public string CurrentWorkspace =>
        string.IsNullOrWhiteSpace(runtimeSettings.WorkspaceRoot)
            ? options.Workspace
            : runtimeSettings.WorkspaceRoot;

    public async Task<NebulaAutonomySettings> GetSettingsAsync(
        CancellationToken cancellationToken = default) =>
        await settingsStore.GetAsync(CurrentUserId, CurrentWorkspace, cancellationToken)
        ?? options.CreateDefaultSettings(DateTimeOffset.UtcNow);

    public Task<NebulaAutonomySettings> SaveSettingsAsync(
        NebulaAutonomySettings settings,
        CancellationToken cancellationToken = default) =>
        settingsStore.SaveAsync(
            settings with
            {
                UserId = CurrentUserId,
                Workspace = CurrentWorkspace,
                UpdatedAt = DateTimeOffset.UtcNow
            },
            cancellationToken);

    public async Task<NebulaAutonomySettings> SetEnabledAsync(
        bool enabled,
        bool paused,
        CancellationToken cancellationToken = default)
    {
        var settings = await GetSettingsAsync(cancellationToken);
        return await SaveSettingsAsync(
            settings with { Enabled = enabled, Paused = paused },
            cancellationToken);
    }

    public Task<IReadOnlyList<NebulaObjective>> GetObjectivesAsync(
        int limit = 100,
        CancellationToken cancellationToken = default) =>
        objectiveService.GetRecentAsync(limit, cancellationToken);

    public Task<IReadOnlyList<NebulaObjective>> GetProposedSuggestionsAsync(
        CancellationToken cancellationToken = default) =>
        objectiveService.GetByStatusAsync(NebulaObjectiveStatus.Proposed, cancellationToken: cancellationToken);

    public async Task<NebulaObjective> CreateObjectiveAsync(
        string title,
        string successCriteria,
        int priority = 50,
        string? workspace = null,
        NebulaInitiativeLevel initiativeLevel = NebulaInitiativeLevel.ReadOnlyApproved,
        string riskClass = "local",
        IReadOnlyList<Guid>? dependsOn = null,
        DateTimeOffset? dueAt = null,
        CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var objective = new NebulaObjective(
            Guid.NewGuid(),
            title,
            NebulaObjectiveOrigin.UserDelegated,
            NebulaObjectiveStatus.Ready,
            successCriteria,
            now,
            dueAt,
            priority,
            dependsOn,
            EstimatedCost: 0,
            workspace ?? CurrentWorkspace,
            ConversationId: null,
            initiativeLevel,
            riskClass,
            MaxAttempts: 3,
            AttemptCount: 0,
            LastRunId: null,
            ApprovedAt: now,
            ApprovedBy: CurrentUserId,
            Version: Guid.NewGuid(),
            UserId: CurrentUserId);
        return await objectiveService.CreateIfAbsentAsync(objective, cancellationToken);
    }

    public Task<NebulaObjective> ApproveSuggestionAsync(
        Guid objectiveId,
        CancellationToken cancellationToken = default) =>
        objectiveService.ApproveSuggestionAsync(objectiveId, CurrentUserId, cancellationToken);

    public Task<NebulaObjective> ChangeStatusAsync(
        Guid objectiveId,
        NebulaObjectiveStatus status,
        CancellationToken cancellationToken = default) =>
        objectiveService.ChangeStatusAsync(objectiveId, status, cancellationToken);

    public Task<bool> DeleteObjectiveAsync(
        Guid objectiveId,
        CancellationToken cancellationToken = default) =>
        objectiveService.DeleteAsync(objectiveId, cancellationToken);

    public Task<IReadOnlyList<NebulaAutonomyJob>> GetJobsAsync(
        int limit = 100,
        CancellationToken cancellationToken = default) =>
        jobStore.GetRecentAsync(limit, cancellationToken);

    public async Task CancelJobAsync(
        Guid jobId,
        CancellationToken cancellationToken = default)
    {
        var job = await jobStore.GetAsync(jobId, cancellationToken);
        if (job is null || job.IsTerminal)
        {
            return;
        }

        if (job.RunId is { } runId)
        {
            await orchestrator.CancelAsync(runId);
        }

        var cancelled = await jobStore.UpdateAsync(
            job with
            {
                Status = NebulaAutonomyJobStatus.Cancelled,
                LeaseOwner = null,
                LeaseExpiresAt = null,
                FinishedAt = DateTimeOffset.UtcNow,
                LastError = "Cancelled by the operator."
            },
            cancellationToken: cancellationToken);
        if (cancelled is null)
        {
            return;
        }

        var objective = await objectiveStore.GetAsync(job.ObjectiveId, cancellationToken);
        if (objective is not null && !objective.IsTerminal)
        {
            await objectiveStore.UpdateAsync(
                objective with { Status = NebulaObjectiveStatus.Paused },
                cancellationToken);
        }
    }

    public Task<IReadOnlyList<NebulaAutonomyNotification>> GetNotificationsAsync(
        int limit = 100,
        CancellationToken cancellationToken = default) =>
        notificationStore.GetRecentAsync(CurrentUserId, limit, cancellationToken);

    public Task MarkNotificationReadAsync(
        Guid notificationId,
        CancellationToken cancellationToken = default) =>
        notificationStore.MarkReadAsync(notificationId, DateTimeOffset.UtcNow, cancellationToken);

    public Task MarkAllNotificationsReadAsync(
        CancellationToken cancellationToken = default) =>
        notificationStore.MarkAllReadAsync(CurrentUserId, DateTimeOffset.UtcNow, cancellationToken);

    public Task<IReadOnlyList<NebulaWatchSubscription>> GetWatchSubscriptionsAsync(
        CancellationToken cancellationToken = default) =>
        watchStore.ListAsync(CurrentUserId, cancellationToken);

    public Task<NebulaWatchSubscription> SaveWatchSubscriptionAsync(
        NebulaWatchSubscription subscription,
        CancellationToken cancellationToken = default) =>
        watchStore.SaveAsync(
            subscription with
            {
                UserId = CurrentUserId,
                Workspace = string.IsNullOrWhiteSpace(subscription.Workspace)
                    ? CurrentWorkspace
                    : subscription.Workspace
            },
            cancellationToken);

    public Task DeleteWatchSubscriptionAsync(
        Guid subscriptionId,
        CancellationToken cancellationToken = default) =>
        watchStore.DeleteAsync(subscriptionId, cancellationToken);
}
