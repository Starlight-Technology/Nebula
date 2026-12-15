using Nebula.Core.Autonomy;
using Nebula.Core.Configuration;

namespace Nebula.Autonomy;

public sealed class AutonomyOptions
{
    public bool Enabled { get; set; }

    private readonly string defaultWorkerId = $"autonomy-{Guid.NewGuid():N}";
    private string? workerId;

    public string WorkerId
    {
        get => workerId ?? defaultWorkerId;
        set
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value?.Trim().Length ?? 0, 128);
            workerId = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }
    }

    public string UserId { get; set; } = "default";

    public string Workspace { get; set; } = string.Empty;

    public string? ModelName { get; set; }

    public int PollIntervalSeconds { get; set; } = 15;

    public int LeaseDurationSeconds { get; set; } = 120;

    public int HeartbeatIntervalSeconds { get; set; } = 20;

    public int RunPollIntervalSeconds { get; set; } = 3;

    public int MaxStepsPerRun { get; set; } = 30;

    public int MaxRetriesPerStep { get; set; } = 3;

    public AutonomyProfile Profile { get; set; } = AutonomyProfile.Standard;

    public NebulaInitiativeLevel? InitiativeLevelOverride { get; set; }

    public NebulaBudget? BudgetOverride { get; set; }

    public TimeSpan PollInterval => TimeSpan.FromSeconds(Math.Max(1, PollIntervalSeconds));

    public TimeSpan LeaseDuration => TimeSpan.FromSeconds(Math.Max(30, LeaseDurationSeconds));

    public TimeSpan HeartbeatInterval =>
        TimeSpan.FromSeconds(Math.Clamp(HeartbeatIntervalSeconds, 5, Math.Max(5, LeaseDurationSeconds / 2)));

    public TimeSpan RunPollInterval =>
        TimeSpan.FromSeconds(Math.Clamp(RunPollIntervalSeconds, 1, HeartbeatInterval.TotalSeconds));

    public NebulaAutonomySettings CreateDefaultSettings(DateTimeOffset now) =>
        NebulaAutonomySettings.CreateDefault(UserId, Workspace, Profile, now) with
        {
            InitiativeLevel = InitiativeLevelOverride
                ?? NebulaAutonomySettings.GetDefaultInitiativeLevel(Profile),
            DefaultBudget = BudgetOverride ?? NebulaBudget.ForProfile(Profile)
        };
}
