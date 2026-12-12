using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Nebula.Core.Autonomy;
using Nebula.Postgres.Context.Entities;

namespace Nebula.Postgres.Context;

public sealed class PostgresAutonomySettingsStore(PostgresContext context) : IAutonomySettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<NebulaAutonomySettings?> GetAsync(
        string userId,
        string workspace,
        CancellationToken cancellationToken = default)
    {
        var entity = await context.NebulaAutonomySettings.AsNoTracking()
            .SingleOrDefaultAsync(value =>
                value.UserId == userId && value.Workspace == workspace,
                cancellationToken);
        entity ??= await context.NebulaAutonomySettings.AsNoTracking()
            .SingleOrDefaultAsync(value =>
                value.UserId == userId && value.Workspace == string.Empty,
                cancellationToken);
        return entity is null ? null : Map(entity);
    }

    public async Task<NebulaAutonomySettings> SaveAsync(
        NebulaAutonomySettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings = settings.Normalize();
        if (!settings.IsValid(out var error))
        {
            throw new ArgumentException(error, nameof(settings));
        }

        var entity = await context.NebulaAutonomySettings
            .SingleOrDefaultAsync(value =>
                value.UserId == settings.UserId && value.Workspace == settings.Workspace,
                cancellationToken);
        if (entity is null)
        {
            entity = new NebulaAutonomySettingsEntity
            {
                Id = Guid.NewGuid(),
                UserId = settings.UserId,
                Workspace = settings.Workspace
            };
            context.NebulaAutonomySettings.Add(entity);
        }

        entity.Enabled = settings.Enabled;
        entity.Paused = settings.Paused;
        entity.InitiativeLevel = (int)settings.InitiativeLevel;
        entity.DailyMaxJobs = settings.DailyMaxJobs;
        entity.MaxConcurrentJobs = settings.MaxConcurrentJobs;
        entity.CooldownSeconds = settings.CooldownSeconds;
        entity.RetryBackoffSeconds = settings.RetryBackoffSeconds;
        entity.MaxAttempts = settings.MaxAttempts;
        entity.QuietHoursStart = settings.QuietHoursStart;
        entity.QuietHoursEnd = settings.QuietHoursEnd;
        entity.TimeZoneId = settings.TimeZoneId;
        entity.ActivityWindowsJson = JsonSerializer.Serialize(settings.ActivityWindows, JsonOptions);
        entity.MutedNotificationKindsJson = JsonSerializer.Serialize(settings.MutedNotificationKinds ?? [], JsonOptions);
        entity.BudgetMaxDurationSeconds = settings.DefaultBudget.MaxDurationSeconds;
        entity.BudgetMaxSteps = settings.DefaultBudget.MaxSteps;
        entity.BudgetMaxToolCalls = settings.DefaultBudget.MaxToolCalls;
        entity.BudgetMaxTokens = settings.DefaultBudget.MaxTokens;
        entity.BudgetMaxCpuPercent = settings.DefaultBudget.MaxCpuPercent;
        entity.BudgetMaxMemoryMb = settings.DefaultBudget.MaxMemoryMb;
        entity.BudgetMaxNetworkBytes = settings.DefaultBudget.MaxNetworkBytes;
        entity.BudgetMaxConcurrentJobs = settings.DefaultBudget.MaxConcurrentJobs;
        entity.WatchEnabled = settings.WatchEnabled;
        entity.UpdatedAt = DateTimeOffset.UtcNow;

        await context.SaveChangesAsync(cancellationToken);
        return Map(entity);
    }

    public async Task DeleteAsync(
        string userId,
        string workspace,
        CancellationToken cancellationToken = default)
    {
        await context.NebulaAutonomySettings
            .Where(value => value.UserId == userId && value.Workspace == workspace)
            .ExecuteDeleteAsync(cancellationToken);
    }

    private static NebulaAutonomySettings Map(NebulaAutonomySettingsEntity entity) => new(
        entity.UserId,
        entity.Workspace,
        entity.Enabled,
        entity.Paused,
        (NebulaInitiativeLevel)entity.InitiativeLevel,
        entity.DailyMaxJobs,
        entity.MaxConcurrentJobs,
        entity.CooldownSeconds,
        entity.RetryBackoffSeconds,
        entity.MaxAttempts,
        entity.QuietHoursStart,
        entity.QuietHoursEnd,
        entity.TimeZoneId,
        ParseWindows(entity.ActivityWindowsJson),
        new NebulaBudget(
            entity.BudgetMaxDurationSeconds,
            entity.BudgetMaxSteps,
            entity.BudgetMaxToolCalls,
            entity.BudgetMaxTokens,
            entity.BudgetMaxCpuPercent,
            entity.BudgetMaxMemoryMb,
            entity.BudgetMaxNetworkBytes,
            entity.BudgetMaxConcurrentJobs),
        entity.WatchEnabled,
        entity.UpdatedAt,
        ParseNotificationKinds(entity.MutedNotificationKindsJson));

    private static IReadOnlyList<NebulaNotificationKind> ParseNotificationKinds(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            var kinds = JsonSerializer.Deserialize<List<int>>(json, JsonOptions) ?? [];
            return kinds
                .Where(kind => Enum.IsDefined(typeof(NebulaNotificationKind), kind))
                .Select(kind => (NebulaNotificationKind)kind)
                .Distinct()
                .ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static IReadOnlyList<NebulaActivityWindow> ParseWindows(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<NebulaActivityWindow>>(json, JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
