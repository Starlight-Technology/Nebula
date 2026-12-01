using Microsoft.Extensions.Logging.Abstractions;
using Nebula.Core.Autonomy;
using Nebula.Core.Configuration;
using Nebula.Core.Identity;
using Nebula.Services.Autonomy;
using Nebula.Services.Identity;

namespace Nebula.Autonomy.Test;

public sealed class AutonomyWatchServiceTest
{
    [Fact]
    public async Task File_change_creates_event_notification_and_suggestion()
    {
        var directory = Path.Combine(Path.GetTempPath(), "nebula-watch-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, "watched.txt");
        await File.WriteAllTextAsync(file, "first");
        try
        {
            var watchStore = new InMemoryWatchSubscriptionStore();
            var notificationStore = new InMemoryAutonomyNotificationStore();
            var objectiveStore = new InMemoryNebulaObjectiveStore();
            var objectives = new NebulaObjectiveService(objectiveStore);
            var service = new AutonomyWatchService(
                watchStore,
                notificationStore,
                objectives,
                NullLogger<AutonomyWatchService>.Instance);
            var settings = NebulaAutonomySettings.CreateDefault("user", directory, AutonomyProfile.Standard) with
            {
                WatchEnabled = true
            };
            var subscription = new NebulaWatchSubscription(
                Guid.NewGuid(),
                "user",
                directory,
                NebulaWatchSourceKind.File,
                file,
                Filter: null,
                Recursive: false,
                Enabled: true,
                DebounceSeconds: 0,
                PollIntervalSeconds: 5,
                LastFingerprint: null,
                LastTriggeredAt: null,
                LastCheckedAt: null,
                CreatedAt: DateTimeOffset.UtcNow);
            await watchStore.SaveAsync(subscription);

            Assert.Equal(0, await service.ScanAsync(settings));

            await File.WriteAllTextAsync(file, "second");
            var stored = (await watchStore.GetAsync(subscription.Id))!;
            await watchStore.SaveAsync(stored with { LastCheckedAt = DateTimeOffset.UtcNow.AddSeconds(-10) });

            Assert.Equal(1, await service.ScanAsync(settings));
            var events = await watchStore.GetEventsAsync(subscription.Id);
            Assert.Single(events);
            Assert.Equal(NebulaWatchEventKind.FileChanged, events[0].Kind);

            var notifications = await notificationStore.GetRecentAsync("user");
            var notification = Assert.Single(notifications);
            Assert.Equal(NebulaNotificationKind.Discovery, notification.Kind);

            var suggestions = await objectiveStore.GetByStatusAsync(NebulaObjectiveStatus.Proposed);
            var suggestion = Assert.Single(suggestions);
            Assert.Equal(NebulaObjectiveOrigin.SystemSuggestion, suggestion.Origin);
            Assert.Null(suggestion.ApprovedAt);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Private_http_targets_are_rejected()
    {
        var watchStore = new InMemoryWatchSubscriptionStore();
        var objectiveStore = new InMemoryNebulaObjectiveStore();
        var service = new AutonomyWatchService(
            watchStore,
            new InMemoryAutonomyNotificationStore(),
            new NebulaObjectiveService(objectiveStore),
            NullLogger<AutonomyWatchService>.Instance);
        var settings = NebulaAutonomySettings.CreateDefault("user", "/tmp", AutonomyProfile.Standard) with
        {
            WatchEnabled = true
        };
        var subscription = new NebulaWatchSubscription(
            Guid.NewGuid(),
            "user",
            "/tmp",
            NebulaWatchSourceKind.HttpEndpoint,
            "http://127.0.0.1:8080/health",
            Filter: null,
            Recursive: false,
            Enabled: true,
            DebounceSeconds: 0,
            PollIntervalSeconds: 5,
            LastFingerprint: null,
            LastTriggeredAt: null,
            LastCheckedAt: null,
            CreatedAt: DateTimeOffset.UtcNow);
        await watchStore.SaveAsync(subscription);

        Assert.Equal(0, await service.ScanAsync(settings));
        var events = await watchStore.GetEventsAsync(subscription.Id);
        Assert.Empty(events);
    }
}
