using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Nebula.Core.Autonomy;
using Nebula.Llama.Client.Telemetry;
using Nebula.Postgres.Context;

namespace Nebula.Autonomy;

public static class AutonomyServiceCollectionExtensions
{
    public static IServiceCollection AddNebulaAutonomy(
        this IServiceCollection services,
        AutonomyOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        services.AddSingleton(options);
        services.TryAddSingleton<ITelemetrySource>(new NullTelemetrySource());
        services.AddScoped<IAutonomySupervisor, AutonomySupervisor>();
        services.AddScoped<AutonomyJobRunner>();
        services.AddScoped<AutonomyWatchService>();
        services.AddScoped<OpenQuestionAutonomyService>();
        services.AddHostedService<AutonomyWorker>();
        return services;
    }

    public static IServiceCollection AddNebulaAutonomyPersistence(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(new AutonomyOptions());
        services.AddScoped<AutonomyControlService>();
        services.AddScoped<IAutonomyJobStore, PostgresAutonomyJobStore>();
        services.AddScoped<IAutonomyObjectiveRecovery, PostgresAutonomyObjectiveRecovery>();
        services.AddScoped<IAutonomySettingsStore, PostgresAutonomySettingsStore>();
        services.AddScoped<PostgresAutonomyNotificationStore>();
        services.AddScoped<IAutonomyNotificationStore>(provider => new FilteredAutonomyNotificationStore(
            provider.GetRequiredService<PostgresAutonomyNotificationStore>(),
            provider.GetRequiredService<IAutonomySettingsStore>(),
            provider.GetRequiredService<ILogger<FilteredAutonomyNotificationStore>>()));
        services.AddScoped<IWatchSubscriptionStore, PostgresWatchSubscriptionStore>();
        return services;
    }

    private sealed class NullTelemetrySource : ITelemetrySource
    {
        public Task<Nebula.Core.Telemetry.HostTelemetrySnapshot?> GetSnapshotAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult<Nebula.Core.Telemetry.HostTelemetrySnapshot?>(null);
    }
}
