using Nebula.Core.Autonomy;
using Nebula.Core.Configuration;

namespace Nebula.Autonomy.Test;

public sealed class AutonomyScheduleTest
{
    [Fact]
    public void Activity_window_restricts_execution()
    {
        var settings = NebulaAutonomySettings.CreateDefault(
            "user",
            "/tmp",
            AutonomyProfile.Standard) with
        {
            TimeZoneId = "UTC",
            ActivityWindows = [new NebulaActivityWindow(DayOfWeek.Tuesday, new TimeOnly(9, 0), new TimeOnly(17, 0))]
        };

        Assert.True(settings.IsWithinActivityWindow(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero)));
        Assert.False(settings.IsWithinActivityWindow(new DateTimeOffset(2026, 12, 1, 18, 0, 0, TimeSpan.Zero)));
        Assert.False(settings.IsWithinActivityWindow(new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void Quiet_hours_support_overnight_ranges()
    {
        var settings = NebulaAutonomySettings.CreateDefault(
            "user",
            "/tmp",
            AutonomyProfile.Standard) with
        {
            TimeZoneId = "UTC",
            QuietHoursStart = new TimeOnly(22, 0),
            QuietHoursEnd = new TimeOnly(6, 0)
        };

        Assert.True(settings.IsQuietHours(new DateTimeOffset(2026, 12, 1, 23, 0, 0, TimeSpan.Zero)));
        Assert.True(settings.IsQuietHours(new DateTimeOffset(2026, 12, 1, 5, 0, 0, TimeSpan.Zero)));
        Assert.False(settings.IsQuietHours(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void Notification_preferences_mute_kinds_and_quiet_hours_but_keep_critical()
    {
        var settings = NebulaAutonomySettings.CreateDefault(
            "user",
            "/tmp",
            AutonomyProfile.Standard) with
        {
            TimeZoneId = "UTC",
            QuietHoursStart = new TimeOnly(22, 0),
            QuietHoursEnd = new TimeOnly(6, 0),
            MutedNotificationKinds = [NebulaNotificationKind.Completed]
        };
        var quiet = new DateTimeOffset(2026, 12, 1, 23, 0, 0, TimeSpan.Zero);
        var day = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

        Assert.False(settings.ShouldNotify(NebulaNotificationKind.Completed, NebulaNotificationSeverity.Success, day));
        Assert.False(settings.ShouldNotify(NebulaNotificationKind.Info, NebulaNotificationSeverity.Info, quiet));
        Assert.True(settings.ShouldNotify(NebulaNotificationKind.Failed, NebulaNotificationSeverity.Critical, quiet));
    }

    [Fact]
    public void Settings_are_normalized_and_validated()
    {
        var settings = (NebulaAutonomySettings.CreateDefault(
            " user ",
            "/tmp",
            AutonomyProfile.Autonomous) with
        {
            DailyMaxJobs = -10,
            MaxAttempts = 0,
            MaxConcurrentJobs = 99
        }).Normalize();

        Assert.True(settings.IsValid(out var error), error);
        Assert.Equal("user", settings.UserId);
        Assert.Equal(0, settings.DailyMaxJobs);
        Assert.Equal(1, settings.MaxAttempts);
        Assert.True(settings.MaxConcurrentJobs <= settings.DefaultBudget.MaxConcurrentJobs);
    }

    [Fact]
    public void Profiles_map_to_initiative_levels()
    {
        Assert.Equal(
            NebulaInitiativeLevel.SuggestOnly,
            NebulaAutonomySettings.GetDefaultInitiativeLevel(AutonomyProfile.Conservative));
        Assert.Equal(
            NebulaInitiativeLevel.ReadOnlyApproved,
            NebulaAutonomySettings.GetDefaultInitiativeLevel(AutonomyProfile.Standard));
        Assert.Equal(
            NebulaInitiativeLevel.LowRiskLocal,
            NebulaAutonomySettings.GetDefaultInitiativeLevel(AutonomyProfile.Autonomous));
    }
}
