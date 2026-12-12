using Microsoft.Extensions.Logging.Abstractions;
using Nebula.Core.Autonomy;
using Nebula.Services.Autonomy;

namespace Nebula.Autonomy.Test;

public sealed class FilteredAutonomyNotificationStoreTest
{
    [Fact]
    public async Task Store_suppresses_muted_and_quiet_notifications()
    {
        var settings = NebulaAutonomySettings.CreateDefault(
            "user",
            "/tmp",
            Nebula.Core.Configuration.AutonomyProfile.Standard) with
        {
            TimeZoneId = "UTC",
            QuietHoursStart = new TimeOnly(22, 0),
            QuietHoursEnd = new TimeOnly(6, 0),
            MutedNotificationKinds = [NebulaNotificationKind.Completed]
        };
        var inner = new InMemoryAutonomyNotificationStore();
        var store = new FilteredAutonomyNotificationStore(
            inner,
            new FakeSettingsStore(settings),
            NullLogger<FilteredAutonomyNotificationStore>.Instance);

        await store.AddAsync(Create(NebulaNotificationKind.Completed, NebulaNotificationSeverity.Success, 12));
        await store.AddAsync(Create(NebulaNotificationKind.Info, NebulaNotificationSeverity.Info, 23));
        await store.AddAsync(Create(NebulaNotificationKind.Failed, NebulaNotificationSeverity.Critical, 23));

        var notifications = await store.GetRecentAsync("user");
        var notification = Assert.Single(notifications);
        Assert.Equal(NebulaNotificationKind.Failed, notification.Kind);
    }

    private static NebulaAutonomyNotification Create(
        NebulaNotificationKind kind,
        NebulaNotificationSeverity severity,
        int hour) =>
        new(
            Guid.NewGuid(),
            "user",
            "/tmp",
            kind,
            severity,
            "Title",
            "Message",
            null,
            null,
            null,
            null,
            new DateTimeOffset(2026, 12, 1, hour, 0, 0, TimeSpan.Zero),
            null);

    private sealed class FakeSettingsStore(NebulaAutonomySettings settings) : IAutonomySettingsStore
    {
        public Task<NebulaAutonomySettings?> GetAsync(
            string userId,
            string workspace,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<NebulaAutonomySettings?>(settings);

        public Task<NebulaAutonomySettings> SaveAsync(
            NebulaAutonomySettings value,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(value);

        public Task DeleteAsync(
            string userId,
            string workspace,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }
}
