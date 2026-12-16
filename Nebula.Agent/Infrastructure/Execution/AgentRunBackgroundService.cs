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
    private readonly Channel<AgentRunWorkItem> _queue = Channel.CreateBounded<AgentRunWorkItem>(64);
    private sealed record ActiveRun(CancellationTokenSource Cancellation, CancellationTokenSource Deadline);
    private static readonly TimeSpan RenewalDeadline = TimeSpan.FromSeconds(60);
    private readonly ConcurrentDictionary<Guid, ActiveRun> _running = new();
    private readonly ConcurrentDictionary<Guid, bool> _pendingCancellation = new();
    private readonly IServiceProvider _serviceProvider;
    private readonly IAgentRunEventPublisher _eventPublisher;
    private readonly ILogger<AgentRunBackgroundService> _logger;
    private readonly TimeProvider _clock;

    public AgentRunBackgroundService(
        IServiceProvider serviceProvider,
        IAgentRunEventPublisher eventPublisher,
        ILogger<AgentRunBackgroundService> logger,
        TimeProvider? clock = null)
    {
        _serviceProvider = serviceProvider;
        _eventPublisher = eventPublisher;
        _logger = logger;
        _clock = clock ?? TimeProvider.System;
    }

    public async ValueTask EnqueueAsync(AgentRunWorkItem workItem, CancellationToken cancellationToken = default)
    {
        if (!_pendingCancellation.TryAdd(workItem.RunId, false))
        {
            throw new InvalidOperationException($"Run {workItem.RunId} is already queued.");
        }

        try
        {
            await _queue.Writer.WriteAsync(workItem, cancellationToken);
        }
        catch
        {
            _pendingCancellation.TryRemove(workItem.RunId, out _);
            throw;
        }
    }

    public bool Cancel(Guid runId)
    {
        if (_pendingCancellation.TryUpdate(runId, true, false))
        {
            return true;
        }

        if (_running.TryGetValue(runId, out var active))
        {
            try
            {
                active.Cancellation.Cancel();
                return true;
            }
            catch (ObjectDisposedException)
            {
                // Completion won the race with cancellation.
                return false;
            }
        }

        return false;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Agent run background service started");

        using var maintenance = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        await ReconcileInterruptedRunsAsync(true, stoppingToken);
        var monitor = MonitorRunsAsync(maintenance.Token);
        try
        {
            await PersistHostPresenceAsync(NebulaPresenceStatus.Idle, "The agent run worker started.");
            await foreach (var workItem in _queue.Reader.ReadAllAsync(stoppingToken))
            {
                await ProcessWorkItemAsync(workItem, stoppingToken);
            }
        }
        finally
        {
            maintenance.Cancel();
            await monitor;
        }

        _logger.LogInformation("Agent run background service stopped");
    }

    private async Task ProcessWorkItemAsync(AgentRunWorkItem workItem, CancellationToken stoppingToken)
    {
        var runId = workItem.RunId;
        using var scope = _serviceProvider.CreateScope();
        var runStore = scope.ServiceProvider.GetService<IAgentRunStore>();
        using var deadline = new CancellationTokenSource(
            runStore is IAgentRunRecoveryStore ? RenewalDeadline : Timeout.InfiniteTimeSpan, _clock);
        var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
            workItem.CancellationToken, stoppingToken, deadline.Token);
        _running[runId] = new ActiveRun(linkedCts, deadline);

        _logger.LogInformation("Processing agent run {RunId}", runId);

        var identityService = scope.ServiceProvider.GetService<NebulaIdentityService>();
        var presenceService = scope.ServiceProvider.GetService<NebulaPresenceService>();
        using var heartbeatCts = CancellationTokenSource.CreateLinkedTokenSource(linkedCts.Token);
        var heartbeatTask = HeartbeatPresenceAsync(presenceService, heartbeatCts.Token);

        try
        {
            _pendingCancellation.TryRemove(runId, out var cancelled);
            if (cancelled || linkedCts.IsCancellationRequested)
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

            if (runStore is IAgentRunRecoveryStore recovery)
            {
                if (await recovery.RefreshRunsAsync([runId], linkedCts.Token) != 1)
                    throw new InvalidOperationException($"Run {runId} is no longer active. Execution refused.");
            }

            await PersistPresenceAsync(
                identityService,
                presenceService,
                NebulaPresenceStatus.Working,
                runId,
                "An agent run is executing.");
            var runner = scope.ServiceProvider.GetRequiredService<IAgentActionRunner>();

            var progress = new AgentRunTypedProgressReporter(_eventPublisher, runId);

            linkedCts.Token.ThrowIfCancellationRequested();
            var turn = await runner.RunAsync(workItem.Request, progress, linkedCts.Token);
            deadline.Token.ThrowIfCancellationRequested();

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

            if (runStore != null)
            {
                var existingRun = await runStore.GetRunAsync(runId, CancellationToken.None)
                    ?? throw new InvalidOperationException($"Agent run {runId} disappeared before completion.");
                var updatedRun = existingRun with
                {
                    Status = turn.ActionStatus?.ToString() ?? "Completed",
                    FinishedAt = existingRun.FinishedAt ?? DateTimeOffset.UtcNow,
                    CurrentPlan = string.IsNullOrWhiteSpace(turn.CurrentPlan) ? existingRun.CurrentPlan : turn.CurrentPlan,
                    Response = turn.Response ?? existingRun.Response
                };
                if (updatedRun != existingRun)
                {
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

            _eventPublisher.Publish(new AgentRunCompletedEvent(runId, DateTimeOffset.UtcNow, turn));
            _logger.LogInformation("Agent run {RunId} completed with status {Status}", runId, turn.ActionStatus);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            const string reason = "Worker could not confirm the run heartbeat within 60 seconds.";
            _logger.LogError("Run {RunId} stopped: {Reason}", runId, reason);
            _eventPublisher.Publish(new AgentRunFailedEvent(runId, DateTimeOffset.UtcNow, reason, null));
            await PersistTerminalStatusAsync(runStore, runId, "Failed", reason, false, overwriteFinished: true);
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

    private async Task MonitorRunsAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15), _clock);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                await ReconcileInterruptedRunsAsync(false, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private async Task ReconcileInterruptedRunsAsync(
        bool startup,
        CancellationToken cancellationToken)
    {
        try
        {
            using var scope = _serviceProvider.CreateScope();
            var runStore = scope.ServiceProvider.GetService<IAgentRunStore>();
            if (runStore is IAgentRunRecoveryStore recovery)
            {
                // Snapshot the queue first. Dequeue adds to _running before
                // removing from _pendingCancellation, so transitions are covered.
                var pending = _pendingCancellation.Keys;
                var active = _running.ToArray();
                var local = pending.Union(active.Select(pair => pair.Key)).ToArray();
                var started = _clock.GetTimestamp();
                var refreshed = await recovery.RefreshRunsAsync(local, cancellationToken);
                foreach (var (id, run) in active)
                {
                    if (refreshed < local.Length)
                    {
                        var saved = await runStore.GetRunAsync(id, cancellationToken);
                        if (saved is null || saved.IsCancelled || saved.Status == "Failed")
                            Cancel(id);
                        if (saved is null || saved.FinishedAt is not null ||
                            !AgentRunStates.IsInterruptedCandidate(saved.Status))
                            continue;
                    }

                    // A slow database response must not extend ownership past
                    // the heartbeat's original timestamp.
                    var remaining = RenewalDeadline - _clock.GetElapsedTime(started);
                    try
                    {
                        run.Deadline.CancelAfter(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero);
                    }
                    catch (ObjectDisposedException)
                    {
                        // Completion raced this heartbeat.
                    }
                }

                var expired = await recovery.FailAbandonedRunsAsync(cancellationToken);
                if (expired > 0)
                    _logger.LogWarning("Marked {Count} runs with expired heartbeats as failed", expired);
                return;
            }

            if (!startup || runStore is null)
            {
                return;
            }

            var runningRuns = await runStore.GetInterruptedRunsAsync(cancellationToken);
            var interrupted = 0;
            var cutoff = DateTimeOffset.UtcNow - TimeSpan.FromSeconds(30);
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
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to reconcile interrupted agent runs");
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
        _queue.Writer.TryComplete();
        await base.StopAsync(cancellationToken);
        while (!cancellationToken.IsCancellationRequested && _queue.Reader.TryRead(out var pending))
        {
            await ProcessWorkItemAsync(pending, new CancellationToken(canceled: true));
        }
        await PersistHostPresenceAsync(NebulaPresenceStatus.Offline, "The agent run worker stopped.");
    }
}
