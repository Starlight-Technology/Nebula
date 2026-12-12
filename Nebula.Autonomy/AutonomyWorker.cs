using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Nebula.Core.Autonomy;
using Nebula.Core.Identity;
using Nebula.Services.Identity;

namespace Nebula.Autonomy;

public sealed class AutonomyWorker(
    IServiceScopeFactory scopeFactory,
    AutonomyOptions options,
    ILogger<AutonomyWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation(
            "Autonomy worker {WorkerId} started for user {UserId} (enabled: {Enabled})",
            options.WorkerId,
            options.UserId,
            options.Enabled);

        while (!stoppingToken.IsCancellationRequested)
        {
            var worked = false;
            try
            {
                using var scope = scopeFactory.CreateScope();
                worked = await TickAsync(scope.ServiceProvider, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Autonomy worker tick failed");
            }

            if (!worked)
            {
                await Task.Delay(options.PollInterval, stoppingToken);
            }
        }

        logger.LogInformation("Autonomy worker {WorkerId} stopped", options.WorkerId);
    }

    private async Task<bool> TickAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        if (!options.Enabled)
        {
            return false;
        }

        var settingsStore = services.GetRequiredService<IAutonomySettingsStore>();
        var jobStore = services.GetRequiredService<IAutonomyJobStore>();
        var objectiveStore = services.GetRequiredService<INebulaObjectiveStore>();
        var supervisor = services.GetRequiredService<IAutonomySupervisor>();
        var now = DateTimeOffset.UtcNow;

        var settings = await settingsStore.GetAsync(options.UserId, options.Workspace, cancellationToken)
            ?? options.CreateDefaultSettings(now);
        if (!settings.Enabled || settings.Paused)
        {
            return false;
        }

        await RecoverExpiredLeasesAsync(settings.UserId, jobStore, objectiveStore, now, cancellationToken);

        var approvalRunner = services.GetRequiredService<AutonomyJobRunner>();
        await approvalRunner.ReconcileWaitingApprovalAsync(settings, cancellationToken);

        if (!settings.IsWithinActivityWindow(now) || settings.IsQuietHours(now))
        {
            return false;
        }

        if (settings.DailyMaxJobs > 0)
        {
            var dayStart = GetDayStartUtc(now, settings.TimeZoneId);
            var startedToday = await jobStore.CountStartedSinceAsync(
                settings.UserId,
                dayStart,
                cancellationToken);
            if (startedToday >= settings.DailyMaxJobs)
            {
                logger.LogDebug(
                    "Autonomy daily limit reached for {UserId}: {Started}/{Limit}",
                    settings.UserId,
                    startedToday,
                    settings.DailyMaxJobs);
                return false;
            }
        }

        var watchService = services.GetRequiredService<AutonomyWatchService>();
        await watchService.ScanAsync(settings, cancellationToken);

        var openQuestionService = services.GetRequiredService<OpenQuestionAutonomyService>();
        await openQuestionService.ScanAsync(settings, cancellationToken);
        await openQuestionService.SyncAsync(settings, cancellationToken);

        var active = await jobStore.CountActiveAsync(settings.UserId, cancellationToken);
        if (active >= settings.MaxConcurrentJobs)
        {
            return false;
        }

        var objectives = await objectiveStore.GetRunnableAsync(
            settings.UserId,
            now,
            limit: 25,
            cancellationToken);
        foreach (var objective in objectives)
        {
            var verdict = supervisor.EvaluatePre(objective, settings, now);
            if (verdict.Decision != NebulaSupervisorDecision.Approve)
            {
                continue;
            }

            var job = new NebulaAutonomyJob(
                Guid.NewGuid(),
                objective.Id,
                settings.UserId,
                objective.WorkspaceRoot ?? settings.Workspace,
                NebulaAutonomyJobStatus.Queued,
                objective.Priority,
                Attempt: 0,
                LeaseOwner: null,
                LeaseExpiresAt: null,
                HeartbeatAt: null,
                AvailableAt: now,
                DeduplicationKey: $"objective:{objective.Id:N}:v{objective.Version:N}",
                RunId: null,
                LastError: null,
                Budget: settings.DefaultBudget,
                Usage: NebulaJobUsage.Empty,
                CreatedAt: now,
                StartedAt: null,
                FinishedAt: null);
            await jobStore.EnqueueAsync(job, cancellationToken);
            logger.LogInformation(
                "Autonomy queued objective {ObjectiveId} ({Title}) as job {JobId}",
                objective.Id,
                objective.Title,
                job.Id);
        }

        var claimed = await jobStore.ClaimNextAsync(
            settings.UserId,
            options.WorkerId,
            DateTimeOffset.UtcNow,
            options.LeaseDuration,
            cancellationToken);
        if (claimed is null)
        {
            return false;
        }

        var runner = services.GetRequiredService<AutonomyJobRunner>();
        try
        {
            await runner.RunAsync(claimed, settings, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Autonomy job {JobId} crashed", claimed.Id);
            await jobStore.UpdateAsync(
                claimed with
                {
                    Status = NebulaAutonomyJobStatus.Failed,
                    LastError = exception.Message,
                    LeaseOwner = null,
                    LeaseExpiresAt = null,
                    FinishedAt = DateTimeOffset.UtcNow
                },
                options.WorkerId,
                CancellationToken.None);
        }

        return true;
    }

    private async Task RecoverExpiredLeasesAsync(
        string userId,
        IAutonomyJobStore jobStore,
        INebulaObjectiveStore objectiveStore,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var recovered = await jobStore.RecoverExpiredLeasesAsync(userId, now, cancellationToken);
        foreach (var job in recovered)
        {
            logger.LogWarning(
                "Recovered expired autonomy lease for job {JobId} (objective {ObjectiveId})",
                job.Id,
                job.ObjectiveId);
            var objective = await objectiveStore.GetAsync(job.ObjectiveId, cancellationToken);
            if (objective is null || objective.IsTerminal)
            {
                continue;
            }

            if (objective.Status != NebulaObjectiveStatus.Ready
                && objective.Status != NebulaObjectiveStatus.Paused)
            {
                await objectiveStore.UpdateAsync(
                    objective with { Status = NebulaObjectiveStatus.Ready },
                    cancellationToken);
            }
        }
    }

    private static DateTimeOffset GetDayStartUtc(DateTimeOffset now, string timeZoneId)
    {
        TimeZoneInfo zone;
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        }
        catch (Exception)
        {
            zone = TimeZoneInfo.Utc;
        }

        var local = TimeZoneInfo.ConvertTime(now, zone);
        var startLocal = new DateTimeOffset(
            local.Year,
            local.Month,
            local.Day,
            0,
            0,
            0,
            local.Offset);
        return startLocal.ToUniversalTime();
    }
}
