namespace Nebula.Postgres.Context.Entities;

public sealed class NebulaAutonomyJobEntity
{
    public Guid Id { get; set; }

    public Guid ObjectiveId { get; set; }

    public string UserId { get; set; } = string.Empty;

    public string Workspace { get; set; } = string.Empty;

    public int Status { get; set; }

    public int Priority { get; set; }

    public int Attempt { get; set; }

    public string? LeaseOwner { get; set; }

    public DateTimeOffset? LeaseExpiresAt { get; set; }

    public DateTimeOffset? HeartbeatAt { get; set; }

    public DateTimeOffset AvailableAt { get; set; }

    public string DeduplicationKey { get; set; } = string.Empty;

    public Guid? RunId { get; set; }

    public string? LastError { get; set; }

    public int MaxDurationSeconds { get; set; }

    public int MaxSteps { get; set; }

    public int MaxToolCalls { get; set; }

    public long MaxTokens { get; set; }

    public double MaxCpuPercent { get; set; }

    public long MaxMemoryMb { get; set; }

    public long MaxNetworkBytes { get; set; }

    public int MaxConcurrentJobs { get; set; }

    public long PromptTokens { get; set; }

    public long CompletionTokens { get; set; }

    public long NetworkBytes { get; set; }

    public int ToolCalls { get; set; }

    public int Steps { get; set; }

    public long ElapsedMilliseconds { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? StartedAt { get; set; }

    public DateTimeOffset? FinishedAt { get; set; }
}

public sealed class NebulaAutonomySettingsEntity
{
    public Guid Id { get; set; }

    public string UserId { get; set; } = string.Empty;

    public string Workspace { get; set; } = string.Empty;

    public bool Enabled { get; set; }

    public bool Paused { get; set; }

    public int InitiativeLevel { get; set; }

    public int DailyMaxJobs { get; set; }

    public int MaxConcurrentJobs { get; set; }

    public int CooldownSeconds { get; set; }

    public int RetryBackoffSeconds { get; set; }

    public int MaxAttempts { get; set; }

    public TimeOnly? QuietHoursStart { get; set; }

    public TimeOnly? QuietHoursEnd { get; set; }

    public string TimeZoneId { get; set; } = "UTC";

    public string ActivityWindowsJson { get; set; } = "[]";

    public string MutedNotificationKindsJson { get; set; } = "[]";

    public int BudgetMaxDurationSeconds { get; set; }

    public int BudgetMaxSteps { get; set; }

    public int BudgetMaxToolCalls { get; set; }

    public long BudgetMaxTokens { get; set; }

    public double BudgetMaxCpuPercent { get; set; }

    public long BudgetMaxMemoryMb { get; set; }

    public long BudgetMaxNetworkBytes { get; set; }

    public int BudgetMaxConcurrentJobs { get; set; }

    public bool WatchEnabled { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class NebulaAutonomyNotificationEntity
{
    public Guid Id { get; set; }

    public string UserId { get; set; } = string.Empty;

    public string Workspace { get; set; } = string.Empty;

    public int Kind { get; set; }

    public int Severity { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Message { get; set; } = string.Empty;

    public string? GroupKey { get; set; }

    public Guid? ObjectiveId { get; set; }

    public Guid? JobId { get; set; }

    public Guid? RunId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? ReadAt { get; set; }
}

public sealed class NebulaWatchSubscriptionEntity
{
    public Guid Id { get; set; }

    public string UserId { get; set; } = string.Empty;

    public string Workspace { get; set; } = string.Empty;

    public int Kind { get; set; }

    public string Target { get; set; } = string.Empty;

    public string? Filter { get; set; }

    public bool Recursive { get; set; }

    public bool Enabled { get; set; }

    public int DebounceSeconds { get; set; }

    public int PollIntervalSeconds { get; set; }

    public string? LastFingerprint { get; set; }

    public DateTimeOffset? LastTriggeredAt { get; set; }

    public DateTimeOffset? LastCheckedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class NebulaWatchEventEntity
{
    public Guid Id { get; set; }

    public Guid SubscriptionId { get; set; }

    public int Kind { get; set; }

    public string Fingerprint { get; set; } = string.Empty;

    public string Summary { get; set; } = string.Empty;

    public DateTimeOffset OccurredAt { get; set; }
}
