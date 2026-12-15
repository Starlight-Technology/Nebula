using Nebula.Core.Configuration;
using Nebula.Core.Identity;

namespace Nebula.Core.Autonomy;

/// <summary>
/// How much initiative the autonomy worker may exercise. Suggestions never
/// imply authorization on their own.
/// </summary>
public enum NebulaInitiativeLevel
{
    SuggestOnly = 0,
    ReadOnlyApproved = 1,
    LowRiskLocal = 2
}

public enum NebulaAutonomyJobStatus
{
    Queued = 0,
    Leased = 1,
    Running = 2,
    WaitingApproval = 3,
    Paused = 4,
    Completed = 5,
    Failed = 6,
    Cancelled = 7,
    Abandoned = 8
}

public enum NebulaNotificationKind
{
    Discovery = 0,
    Blocked = 1,
    ApprovalRequired = 2,
    Completed = 3,
    Failed = 4,
    Info = 5
}

public enum NebulaNotificationSeverity
{
    Info = 0,
    Success = 1,
    Warning = 2,
    Critical = 3
}

public enum NebulaWatchSourceKind
{
    File = 0,
    GitRepository = 1,
    HttpEndpoint = 2,
    ResearchSource = 3
}

public enum NebulaWatchEventKind
{
    FileChanged = 0,
    GitChanged = 1,
    EndpointChanged = 2,
    ResearchChanged = 3,
    Error = 4
}

/// <summary>
/// Resource limits applied to a single autonomy job. A zero value means
/// "no explicit limit" for that dimension.
/// </summary>
public sealed record NebulaBudget(
    int MaxDurationSeconds = 0,
    int MaxSteps = 0,
    int MaxToolCalls = 0,
    long MaxTokens = 0,
    double MaxCpuPercent = 0,
    long MaxMemoryMb = 0,
    long MaxNetworkBytes = 0,
    int MaxConcurrentJobs = 1)
{
    public bool IsValid(out string error)
    {
        if (MaxDurationSeconds < 0
            || MaxSteps < 0
            || MaxToolCalls < 0
            || MaxTokens < 0
            || MaxCpuPercent is < 0 or > 100
            || MaxMemoryMb < 0
            || MaxNetworkBytes < 0
            || MaxConcurrentJobs < 1)
        {
            error = "Budget limits must be non-negative, CPU percent must be 0-100, and concurrency must be at least 1.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    public bool HasTokenBudget => MaxTokens > 0;

    public bool HasNetworkBudget => MaxNetworkBytes > 0;

    public bool HasToolCallBudget => MaxToolCalls > 0;

    public bool HasDurationBudget => MaxDurationSeconds > 0;

    public static NebulaBudget ForProfile(AutonomyProfile profile) => profile switch
    {
        AutonomyProfile.Conservative => new NebulaBudget(900, 20, 20, 100_000, 90, 4_096, 10_000_000, 1),
        AutonomyProfile.Autonomous => new NebulaBudget(3_600, 80, 80, 400_000, 98, 16_384, 200_000_000, 2),
        AutonomyProfile.Lab => new NebulaBudget(7_200, 160, 160, 800_000, 100, 32_768, 1_000_000_000, 4),
        _ => new NebulaBudget(1_800, 40, 40, 200_000, 95, 8_192, 50_000_000, 1)
    };
}

public sealed record NebulaJobUsage(
    long PromptTokens,
    long CompletionTokens,
    long NetworkBytes,
    int ToolCalls,
    int Steps,
    long ElapsedMilliseconds)
{
    public static readonly NebulaJobUsage Empty = new(0, 0, 0, 0, 0, 0);

    public long TotalTokens => PromptTokens + CompletionTokens;

    public bool IsValid(out string error)
    {
        if (PromptTokens < 0
            || CompletionTokens < 0
            || NetworkBytes < 0
            || ToolCalls < 0
            || Steps < 0
            || ElapsedMilliseconds < 0)
        {
            error = "Usage counters cannot be negative.";
            return false;
        }

        error = string.Empty;
        return true;
    }
}

public sealed record NebulaActivityWindow(DayOfWeek Day, TimeOnly Start, TimeOnly End)
{
    public bool Contains(DayOfWeek day, TimeOnly time) =>
        Day == day && (Start <= End
            ? time >= Start && time < End
            : time >= Start || time < End);

    public bool IsValid(out string error)
    {
        if (!Enum.IsDefined(Day))
        {
            error = "Activity window day is unknown.";
            return false;
        }

        if (Start == End)
        {
            error = "Activity window start and end must differ.";
            return false;
        }

        error = string.Empty;
        return true;
    }
}

public sealed record NebulaAutonomySettings(
    string UserId,
    string Workspace,
    bool Enabled,
    bool Paused,
    NebulaInitiativeLevel InitiativeLevel,
    int DailyMaxJobs,
    int MaxConcurrentJobs,
    int CooldownSeconds,
    int RetryBackoffSeconds,
    int MaxAttempts,
    TimeOnly? QuietHoursStart,
    TimeOnly? QuietHoursEnd,
    string TimeZoneId,
    IReadOnlyList<NebulaActivityWindow> ActivityWindows,
    NebulaBudget DefaultBudget,
    bool WatchEnabled,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<NebulaNotificationKind>? MutedNotificationKinds = null)
{
    public const int MaxDailyJobs = 1_000;
    public const int DefaultDailyMaxJobs = 20;

    public static NebulaAutonomySettings CreateDefault(
        string userId,
        string workspace,
        AutonomyProfile profile,
        DateTimeOffset? now = null) =>
        new(
            userId ?? string.Empty,
            workspace ?? string.Empty,
            Enabled: false,
            Paused: true,
            GetDefaultInitiativeLevel(profile),
            DefaultDailyMaxJobs,
            Math.Max(1, NebulaBudget.ForProfile(profile).MaxConcurrentJobs),
            CooldownSeconds: 300,
            RetryBackoffSeconds: 60,
            MaxAttempts: 3,
            QuietHoursStart: null,
            QuietHoursEnd: null,
            TimeZoneId: "UTC",
            ActivityWindows: [],
            DefaultBudget: NebulaBudget.ForProfile(profile),
            WatchEnabled: false,
            UpdatedAt: now ?? DateTimeOffset.UtcNow,
            MutedNotificationKinds: []);

    public static NebulaInitiativeLevel GetDefaultInitiativeLevel(AutonomyProfile profile) => profile switch
    {
        AutonomyProfile.Conservative => NebulaInitiativeLevel.SuggestOnly,
        AutonomyProfile.Autonomous or AutonomyProfile.Lab => NebulaInitiativeLevel.LowRiskLocal,
        _ => NebulaInitiativeLevel.ReadOnlyApproved
    };

    public NebulaAutonomySettings Normalize()
    {
        var budget = DefaultBudget ?? NebulaBudget.ForProfile(AutonomyProfile.Standard);
        return this with
        {
            UserId = UserId?.Trim() ?? string.Empty,
            Workspace = Workspace?.Trim() ?? string.Empty,
            DailyMaxJobs = Math.Clamp(DailyMaxJobs, 0, MaxDailyJobs),
            MaxConcurrentJobs = Math.Clamp(
                MaxConcurrentJobs,
                1,
                Math.Max(1, budget.MaxConcurrentJobs > 0 ? budget.MaxConcurrentJobs : 1)),
            CooldownSeconds = Math.Max(0, CooldownSeconds),
            RetryBackoffSeconds = Math.Max(0, RetryBackoffSeconds),
            MaxAttempts = Math.Clamp(MaxAttempts, 1, 20),
            TimeZoneId = string.IsNullOrWhiteSpace(TimeZoneId) ? "UTC" : TimeZoneId.Trim(),
            ActivityWindows = ActivityWindows?
                .Where(window => window is not null && window.IsValid(out _))
                .ToList() ?? [],
            DefaultBudget = budget,
            UpdatedAt = UpdatedAt == default ? DateTimeOffset.UtcNow : UpdatedAt,
            MutedNotificationKinds = (MutedNotificationKinds ?? [])
                .Where(kind => Enum.IsDefined(kind))
                .Distinct()
                .ToList()
        };
    }

    public bool IsValid(out string error)
    {
        if (string.IsNullOrWhiteSpace(UserId) || UserId.Length > 128)
        {
            error = "An autonomy settings entry requires a user id of at most 128 characters.";
            return false;
        }

        if (Workspace.Length > 2048)
        {
            error = "The autonomy workspace exceeds the supported length.";
            return false;
        }

        if (!Enum.IsDefined(InitiativeLevel))
        {
            error = "The initiative level is unknown.";
            return false;
        }

        if (DailyMaxJobs < 0 || DailyMaxJobs > MaxDailyJobs
            || MaxConcurrentJobs < 1
            || CooldownSeconds < 0
            || RetryBackoffSeconds < 0
            || MaxAttempts < 1)
        {
            error = "Autonomy schedule limits are outside the supported range.";
            return false;
        }

        if (QuietHoursStart.HasValue != QuietHoursEnd.HasValue)
        {
            error = "Quiet hours require both a start and an end.";
            return false;
        }

        if (!DefaultBudget.IsValid(out error))
        {
            return false;
        }

        if (ActivityWindows is null || ActivityWindows.Any(window => window is null || !window.IsValid(out _)))
        {
            error = "Activity windows must be valid.";
            return false;
        }

        if (MutedNotificationKinds is not null && MutedNotificationKinds.Any(kind => !Enum.IsDefined(kind)))
        {
            error = "Muted notification kinds must be valid.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    public bool IsWithinActivityWindow(DateTimeOffset now)
    {
        if (ActivityWindows.Count == 0)
        {
            return true;
        }

        TimeZoneInfo zone;
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(TimeZoneId);
        }
        catch (Exception)
        {
            zone = TimeZoneInfo.Utc;
        }

        var local = TimeZoneInfo.ConvertTime(now, zone);
        return ActivityWindows.Any(window =>
            window.Contains(local.DayOfWeek, TimeOnly.FromDateTime(local.DateTime)));
    }

    public bool IsQuietHours(DateTimeOffset now)
    {
        if (QuietHoursStart is null || QuietHoursEnd is null)
        {
            return false;
        }

        TimeZoneInfo zone;
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(TimeZoneId);
        }
        catch (Exception)
        {
            zone = TimeZoneInfo.Utc;
        }

        var local = TimeZoneInfo.ConvertTime(now, zone);
        var time = TimeOnly.FromDateTime(local.DateTime);
        var start = QuietHoursStart.Value;
        var end = QuietHoursEnd.Value;
        return start <= end
            ? time >= start && time < end
            : time >= start || time < end;
    }

    public bool ShouldNotify(
        NebulaNotificationKind kind,
        NebulaNotificationSeverity severity,
        DateTimeOffset now)
    {
        if (MutedNotificationKinds?.Contains(kind) == true)
        {
            return false;
        }

        return severity == NebulaNotificationSeverity.Critical || !IsQuietHours(now);
    }
}

public sealed record NebulaAutonomyJob(
    Guid Id,
    Guid ObjectiveId,
    string UserId,
    string Workspace,
    NebulaAutonomyJobStatus Status,
    int Priority,
    int Attempt,
    string? LeaseOwner,
    DateTimeOffset? LeaseExpiresAt,
    DateTimeOffset? HeartbeatAt,
    DateTimeOffset AvailableAt,
    string DeduplicationKey,
    Guid? RunId,
    string? LastError,
    NebulaBudget Budget,
    NebulaJobUsage Usage,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt)
{
    public bool IsTerminal => Status is
        NebulaAutonomyJobStatus.Completed
        or NebulaAutonomyJobStatus.Failed
        or NebulaAutonomyJobStatus.Cancelled
        or NebulaAutonomyJobStatus.Abandoned;

    public bool IsLeaseExpired(DateTimeOffset now) =>
        Status is NebulaAutonomyJobStatus.Leased or NebulaAutonomyJobStatus.Running
        && LeaseExpiresAt is { } expires
        && expires <= now;

    public bool IsValid(out string error)
    {
        if (Id == Guid.Empty || ObjectiveId == Guid.Empty)
        {
            error = "A job requires a non-empty id and objective id.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(UserId) || UserId.Length > 128)
        {
            error = "A job requires a user id of at most 128 characters.";
            return false;
        }

        if (Workspace.Length > 2048)
        {
            error = "The job workspace exceeds the supported length.";
            return false;
        }

        if (!Enum.IsDefined(Status) || Priority is < 0 or > 100 || Attempt < 0)
        {
            error = "The job status, priority, or attempt is outside the supported range.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(DeduplicationKey) || DeduplicationKey.Length > 256)
        {
            error = "A job requires a deduplication key of at most 256 characters.";
            return false;
        }

        if (!Budget.IsValid(out error) || !Usage.IsValid(out error))
        {
            return false;
        }

        error = string.Empty;
        return true;
    }
}

public sealed record NebulaAutonomyNotification(
    Guid Id,
    string UserId,
    string Workspace,
    NebulaNotificationKind Kind,
    NebulaNotificationSeverity Severity,
    string Title,
    string Message,
    string? GroupKey,
    Guid? ObjectiveId,
    Guid? JobId,
    Guid? RunId,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ReadAt)
{
    public bool IsValid(out string error)
    {
        if (Id == Guid.Empty || string.IsNullOrWhiteSpace(UserId) || UserId.Length > 128)
        {
            error = "A notification requires a non-empty id and user id.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(Title) || Title.Length > 256
            || string.IsNullOrWhiteSpace(Message) || Message.Length > 4000)
        {
            error = "Notification title or message is missing or too long.";
            return false;
        }

        if (!Enum.IsDefined(Kind) || !Enum.IsDefined(Severity))
        {
            error = "Notification kind or severity is unknown.";
            return false;
        }

        error = string.Empty;
        return true;
    }
}

public sealed record NebulaWatchSubscription(
    Guid Id,
    string UserId,
    string Workspace,
    NebulaWatchSourceKind Kind,
    string Target,
    string? Filter,
    bool Recursive,
    bool Enabled,
    int DebounceSeconds,
    int PollIntervalSeconds,
    string? LastFingerprint,
    DateTimeOffset? LastTriggeredAt,
    DateTimeOffset? LastCheckedAt,
    DateTimeOffset CreatedAt)
{
    public bool IsValid(out string error)
    {
        if (Id == Guid.Empty || string.IsNullOrWhiteSpace(UserId) || UserId.Length > 128)
        {
            error = "A watch subscription requires a non-empty id and user id.";
            return false;
        }

        if (!Enum.IsDefined(Kind))
        {
            error = "The watch source kind is unknown.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(Target) || Target.Length > 2048)
        {
            error = "A watch subscription requires a target of at most 2048 characters.";
            return false;
        }

        if (Filter is { Length: > 512 })
        {
            error = "The watch filter exceeds the supported length.";
            return false;
        }

        if (DebounceSeconds < 0 || PollIntervalSeconds < 5)
        {
            error = "Watch debounce must be non-negative and the poll interval at least 5 seconds.";
            return false;
        }

        error = string.Empty;
        return true;
    }
}

public sealed record NebulaWatchEvent(
    Guid Id,
    Guid SubscriptionId,
    NebulaWatchEventKind Kind,
    string Fingerprint,
    string Summary,
    DateTimeOffset OccurredAt)
{
    public bool IsValid(out string error)
    {
        if (Id == Guid.Empty || SubscriptionId == Guid.Empty)
        {
            error = "A watch event requires non-empty ids.";
            return false;
        }

        if (!Enum.IsDefined(Kind))
        {
            error = "The watch event kind is unknown.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(Fingerprint) || Fingerprint.Length > 256
            || string.IsNullOrWhiteSpace(Summary) || Summary.Length > 2000)
        {
            error = "Watch event fingerprint or summary is missing or too long.";
            return false;
        }

        error = string.Empty;
        return true;
    }
}

public enum NebulaSupervisorDecision
{
    Approve = 0,
    PauseForApproval = 1,
    Retry = 2,
    Fail = 3
}

public sealed record NebulaSupervisorVerdict(
    NebulaSupervisorDecision Decision,
    string Reason)
{
    public bool IsValid(out string error)
    {
        if (!Enum.IsDefined(Decision) || string.IsNullOrWhiteSpace(Reason) || Reason.Length > 2000)
        {
            error = "A supervisor verdict requires a known decision and a reason of at most 2000 characters.";
            return false;
        }

        error = string.Empty;
        return true;
    }
}

public interface IAutonomyObjectiveRecovery
{
    Task<int> ReconcileAsync(string userId, DateTimeOffset finishedBefore, CancellationToken cancellationToken = default);
}

public interface IAutonomyJobStore
{
    Task<NebulaAutonomyJob> EnqueueAsync(
        NebulaAutonomyJob job,
        CancellationToken cancellationToken = default);

    Task<NebulaAutonomyJob?> ClaimNextAsync(
        string userId,
        string workerId,
        DateTimeOffset now,
        TimeSpan leaseDuration,
        CancellationToken cancellationToken = default);

    Task<bool> HeartbeatAsync(
        Guid jobId,
        string workerId,
        DateTimeOffset now,
        TimeSpan leaseDuration,
        NebulaJobUsage? usage = null,
        CancellationToken cancellationToken = default);

    Task<NebulaAutonomyJob?> GetAsync(Guid jobId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NebulaAutonomyJob>> GetRecentAsync(
        int limit = 50,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NebulaAutonomyJob>> GetActiveAsync(
        string userId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NebulaAutonomyJob>> GetByObjectiveAsync(
        Guid objectiveId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NebulaAutonomyJob>> GetByStatusAsync(
        string userId,
        NebulaAutonomyJobStatus status,
        int limit = 50,
        CancellationToken cancellationToken = default);

    Task<NebulaAutonomyJob?> UpdateAsync(
        NebulaAutonomyJob job,
        string? expectedLeaseOwner = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NebulaAutonomyJob>> RecoverExpiredLeasesAsync(
        string userId,
        DateTimeOffset now,
        CancellationToken cancellationToken = default);

    Task<int> CountStartedSinceAsync(
        string userId,
        DateTimeOffset since,
        CancellationToken cancellationToken = default);

    Task<int> CountActiveAsync(
        string userId,
        CancellationToken cancellationToken = default);

    Task<int> DeleteFinishedBeforeAsync(
        DateTimeOffset cutoff,
        CancellationToken cancellationToken = default);
}

public interface IAutonomySettingsStore
{
    Task<NebulaAutonomySettings?> GetAsync(
        string userId,
        string workspace,
        CancellationToken cancellationToken = default);

    Task<NebulaAutonomySettings> SaveAsync(
        NebulaAutonomySettings settings,
        CancellationToken cancellationToken = default);

    Task DeleteAsync(
        string userId,
        string workspace,
        CancellationToken cancellationToken = default);
}

public interface IAutonomyNotificationStore
{
    Task AddAsync(
        NebulaAutonomyNotification notification,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NebulaAutonomyNotification>> GetRecentAsync(
        string userId,
        int limit = 100,
        CancellationToken cancellationToken = default);

    Task MarkReadAsync(
        Guid notificationId,
        DateTimeOffset readAt,
        CancellationToken cancellationToken = default);

    Task MarkAllReadAsync(
        string userId,
        DateTimeOffset readAt,
        CancellationToken cancellationToken = default);

    Task DeleteAsync(Guid notificationId, CancellationToken cancellationToken = default);
}

public interface IWatchSubscriptionStore
{
    Task<NebulaWatchSubscription?> GetAsync(
        Guid subscriptionId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NebulaWatchSubscription>> ListAsync(
        string userId,
        CancellationToken cancellationToken = default);

    Task<NebulaWatchSubscription> SaveAsync(
        NebulaWatchSubscription subscription,
        CancellationToken cancellationToken = default);

    Task DeleteAsync(Guid subscriptionId, CancellationToken cancellationToken = default);

    Task AddEventAsync(
        NebulaWatchEvent watchEvent,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NebulaWatchEvent>> GetEventsAsync(
        Guid subscriptionId,
        int limit = 50,
        CancellationToken cancellationToken = default);
}
