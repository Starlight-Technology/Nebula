using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Nebula.Agent.Application;
using Nebula.Agent.Application.Events;
using Nebula.Agent.Data;
using Nebula.Core.Agent;
using Nebula.Core.Identity;
using Nebula.Services.Identity;

namespace Nebula.Agent.Infrastructure.Execution;

public sealed class AgentRunBackgroundService : BackgroundService, IAgentRunQueue
{
    private readonly Channel<AgentRunWorkItem> _queue = Channel.CreateUnbounded<AgentRunWorkItem>();
    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> _running = new();
    private readonly ConcurrentDictionary<Guid, byte> _cancelled = new();
    private readonly IServiceProvider _serviceProvider;
    private readonly IAgentRunEventPublisher _eventPublisher;
    private readonly ILogger<AgentRunBackgroundService> _logger;

    public AgentRunBackgroundService(
        IServiceProvider serviceProvider,
        IAgentRunEventPublisher eventPublisher,
        ILogger<AgentRunBackgroundService> logger)
    {
        _serviceProvider = serviceProvider;
        _eventPublisher = eventPublisher;
        _logger = logger;
    }

    public ValueTask EnqueueAsync(AgentRunWorkItem workItem, CancellationToken cancellationToken = default)
        => _queue.Writer.WriteAsync(workItem, cancellationToken);

    public bool Cancel(Guid runId)
    {
        if (_running.TryGetValue(runId, out var cancellation))
        {
            cancellation.Cancel();
            return true;
        }

        _cancelled[runId] = 0;
        return false;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Agent run background service started");

        await ReconcileInterruptedRunsAsync(DateTimeOffset.UtcNow, stoppingToken);
        await PersistHostPresenceAsync(NebulaPresenceStatus.Idle, "The agent run worker started.");

        await foreach (var workItem in _queue.Reader.ReadAllAsync(stoppingToken))
        {
            await ProcessWorkItemAsync(workItem, stoppingToken);
        }

        _logger.LogInformation("Agent run background service stopped");
    }

    private async Task ProcessWorkItemAsync(AgentRunWorkItem workItem, CancellationToken stoppingToken)
    {
        var runId = workItem.RunId;
        var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(workItem.CancellationToken, stoppingToken);
        _running[runId] = linkedCts;

        _logger.LogInformation("Processing agent run {RunId}", runId);

        using var scope = _serviceProvider.CreateScope();
        var runStore = scope.ServiceProvider.GetService<IAgentRunStore>();
        var identityService = scope.ServiceProvider.GetService<NebulaIdentityService>();
        var presenceService = scope.ServiceProvider.GetService<NebulaPresenceService>();
        using var heartbeatCts = CancellationTokenSource.CreateLinkedTokenSource(linkedCts.Token);
        var heartbeatTask = HeartbeatPresenceAsync(presenceService, heartbeatCts.Token);

        try
        {
            if (_cancelled.TryRemove(runId, out _))
            {
                linkedCts.Cancel();
                const string queuedCancelledResponse = "Run cancelado antes da conclusão.";
                await PersistTerminalStatusAsync(
                    runStore,
                    runId,
                    status: "Cancelled",
                    response: queuedCancelledResponse,
                    isCancelled: true,
                    overwriteFinished: true);
                await PersistPresenceAsync(
                    identityService,
                    presenceService,
                    NebulaPresenceStatus.Idle,
                    runId,
                    "The agent run was cancelled before execution.");
                _eventPublisher.Publish(new AgentRunCancelledEvent(runId, DateTimeOffset.UtcNow));
                _logger.LogInformation("Agent run {RunId} cancelled before execution", runId);
                return;
            }

            await PersistPresenceAsync(
                identityService,
                presenceService,
                NebulaPresenceStatus.Working,
                runId,
                "An agent run is executing.");
            var runner = scope.ServiceProvider.GetRequiredService<IAgentActionRunner>();

            var progress = new AgentRunTypedProgressReporter(_eventPublisher, runId);

            var turn = await runner.RunAsync(workItem.Request, progress, linkedCts.Token);

            if (turn.IsCancelled || turn.ActionStatus == ActionExecutionStatus.Cancelled)
            {
                const string cancelledResponse = "Run cancelado antes da conclusão.";
                await PersistTerminalStatusAsync(
                    runStore,
                    runId,
                    status: "Cancelled",
                    response: turn.Response ?? cancelledResponse,
                    isCancelled: true,
                    overwriteFinished: true);
                await PersistPresenceAsync(
                    identityService,
                    presenceService,
                    NebulaPresenceStatus.Idle,
                    runId,
                    "The agent run was cancelled.");
                _eventPublisher.Publish(
                    new AgentRunCancelledEvent(runId, DateTimeOffset.UtcNow, turn));
                _logger.LogInformation("Agent run {RunId} cancelled", runId);
                return;
            }

            if (turn.ActionStatus is
                ActionExecutionStatus.Failed or
                ActionExecutionStatus.Unsafe or
                ActionExecutionStatus.Blocked)
            {
                var status = turn.ActionStatus.Value.ToString();
                var response = turn.Response ?? $"Agent run finished with status {status}.";
                await PersistTerminalStatusAsync(
                    runStore,
                    runId,
                    status,
                    response,
                    isCancelled: false,
                    overwriteFinished: true);
                await PersistPresenceAsync(
                    identityService,
                    presenceService,
                    NebulaPresenceStatus.Blocked,
                    runId,
                    $"The agent run ended with status {status}.");
                _eventPublisher.Publish(
                    new AgentRunFailedEvent(
                        runId,
                        DateTimeOffset.UtcNow,
                        response,
                        turn));
                _logger.LogInformation(
                    "Agent run {RunId} finished with failure status {Status}",
                    runId,
                    status);
                return;
            }

            _eventPublisher.Publish(new AgentRunCompletedEvent(runId, DateTimeOffset.UtcNow, turn));

            if (runStore != null)
            {
                var existingRun = await runStore.GetRunAsync(runId, CancellationToken.None);
                if (existingRun != null)
                {
                    var updatedRun = existingRun with
                    {
                        Status = turn.ActionStatus?.ToString() ?? "Completed",
                        FinishedAt = DateTimeOffset.UtcNow,
                        CurrentPlan = turn.CurrentPlan
                    };
                    await runStore.SaveRunAsync(updatedRun, CancellationToken.None);
                }
            }

            var presenceStatus = turn.ActionStatus switch
            {
                ActionExecutionStatus.AwaitingApproval => NebulaPresenceStatus.WaitingForUser,
                ActionExecutionStatus.Blocked or ActionExecutionStatus.Failed or ActionExecutionStatus.Unsafe =>
                    NebulaPresenceStatus.Blocked,
                _ => NebulaPresenceStatus.Idle
            };
            await PersistPresenceAsync(
                identityService,
                presenceService,
                presenceStatus,
                runId,
                $"The agent run ended with status {turn.ActionStatus?.ToString() ?? "Completed"}.");

            _logger.LogInformation("Agent run {RunId} completed with status {Status}", runId, turn.ActionStatus);
        }
        catch (OperationCanceledException) when (linkedCts.Token.IsCancellationRequested)
        {
            await PersistTerminalStatusAsync(
                runStore,
                runId,
                status: "Cancelled",
                response: "Run cancelado antes da conclusão.",
                isCancelled: true);
            await PersistPresenceAsync(
                identityService,
                presenceService,
                NebulaPresenceStatus.Idle,
                runId,
                "The agent run was cancelled.");
            _eventPublisher.Publish(new AgentRunCancelledEvent(runId, DateTimeOffset.UtcNow));
            _logger.LogInformation("Agent run {RunId} cancelled", runId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Agent run {RunId} failed", runId);
            await PersistTerminalStatusAsync(
                runStore,
                runId,
                status: "Failed",
                response: $"Agent run failed: {ex.Message}",
                isCancelled: false);
            await PersistPresenceAsync(
                identityService,
                presenceService,
                NebulaPresenceStatus.Blocked,
                runId,
                "The agent run failed before completion.");
            _eventPublisher.Publish(new AgentRunFailedEvent(runId, DateTimeOffset.UtcNow, ex.Message, null));
        }
        finally
        {
            heartbeatCts.Cancel();
            try
            {
                await heartbeatTask;
            }
            catch (OperationCanceledException)
            {
            }

            _running.TryRemove(runId, out _);
            linkedCts.Dispose();
        }
    }

    private async Task ReconcileInterruptedRunsAsync(
        DateTimeOffset startupUtc,
        CancellationToken cancellationToken)
    {
        try
        {
            using var scope = _serviceProvider.CreateScope();
            var runStore = scope.ServiceProvider.GetService<IAgentRunStore>();
            if (runStore is null)
            {
                return;
            }

            var runningRuns = await runStore.GetInterruptedRunsAsync(cancellationToken);
            var interrupted = 0;
            var cutoff = startupUtc - TimeSpan.FromSeconds(30);
            foreach (var run in runningRuns)
            {
                if (run.StartedAt >= cutoff)
                {
                    continue;
                }

                await runStore.SaveRunAsync(
                    run with
                    {
                        Status = "Failed",
                        FinishedAt = DateTimeOffset.UtcNow,
                        Response = "Agent run interrupted: the application restarted before the run finished."
                    },
                    CancellationToken.None);
                interrupted++;
            }

            if (interrupted > 0)
            {
                _logger.LogWarning(
                    "Marked {Count} interrupted agent run(s) as Failed on startup",
                    interrupted);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to reconcile interrupted agent runs on startup");
        }
    }

    private async Task PersistTerminalStatusAsync(
        IAgentRunStore? runStore,
        Guid runId,
        string status,
        string response,
        bool isCancelled,
        bool overwriteFinished = false)
    {
        if (runStore is null)
        {
            return;
        }

        try
        {
            var existingRun = await runStore.GetRunAsync(runId, CancellationToken.None);
            if (existingRun is null ||
                (!overwriteFinished && existingRun.FinishedAt is not null))
            {
                return;
            }

            await runStore.SaveRunAsync(
                existingRun with
                {
                    Status = status,
                    FinishedAt = DateTimeOffset.UtcNow,
                    Response = response,
                    IsCancelled = isCancelled
                },
                CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to persist {Status} status for agent run {RunId}", status, runId);
        }
    }

    private async Task PersistPresenceAsync(
        NebulaIdentityService? identityService,
        NebulaPresenceService? presenceService,
        NebulaPresenceStatus status,
        Guid runId,
        string reason)
    {
        if (identityService is null && presenceService is null)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var activity = status is NebulaPresenceStatus.Working
            or NebulaPresenceStatus.Thinking
            or NebulaPresenceStatus.Researching
            ? "Agent run"
            : null;
        var scopedState = new NebulaPresenceState(
            status,
            activity,
            $"run:{runId:D}",
            now,
            now,
            reason,
            now);
        try
        {
            if (presenceService is not null)
            {
                await presenceService.SaveAsync(
                    AgentRunPresenceScope,
                    scopedState,
                    CancellationToken.None,
                    source: "agent-run-worker");
            }
            else if (identityService is not null)
            {
                await identityService.SavePresenceAsync(
                    scopedState,
                    CancellationToken.None,
                    source: "agent-run-worker");
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to persist Nebula presence state {Status}", status);
        }
    }

    private static NebulaPresenceScope AgentRunPresenceScope =>
        NebulaPresenceScope.Create(null, null, "agent-run-worker");

    private async Task HeartbeatPresenceAsync(
        NebulaPresenceService? presenceService,
        CancellationToken cancellationToken)
    {
        if (presenceService is null)
        {
            return;
        }

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(15), cancellationToken);
                await presenceService.HeartbeatAsync(
                    AgentRunPresenceScope,
                    DateTimeOffset.UtcNow,
                    cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Presence heartbeat stopped");
        }
    }

    private async Task PersistHostPresenceAsync(NebulaPresenceStatus status, string reason)
    {
        try
        {
            using var scope = _serviceProvider.CreateScope();
            var identityService = scope.ServiceProvider.GetService<NebulaIdentityService>();
            var presenceService = scope.ServiceProvider.GetService<NebulaPresenceService>();
            if (identityService is null && presenceService is null)
            {
                return;
            }

            var now = DateTimeOffset.UtcNow;
            var state = new NebulaPresenceState(
                status,
                null,
                "agent-run-worker",
                now,
                now,
                reason,
                now);
            if (presenceService is not null)
            {
                await presenceService.SaveAsync(
                    AgentRunPresenceScope,
                    state,
                    CancellationToken.None,
                    source: "agent-run-worker");
            }
            else if (identityService is not null)
            {
                await identityService.SavePresenceAsync(
                    state,
                    CancellationToken.None,
                    source: "agent-run-worker");
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to persist agent run worker presence state {Status}", status);
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        _queue.Writer.Complete();
        await base.StopAsync(cancellationToken);
        await PersistHostPresenceAsync(NebulaPresenceStatus.Offline, "The agent run worker stopped.");
    }
}
