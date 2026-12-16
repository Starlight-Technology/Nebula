using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;

using Nebula.Agent.Application;
using Nebula.Agent.Application.Events;
using Nebula.Agent.Infrastructure.Execution;
using Nebula.Core.Agent;
using Nebula.Core.Identity;
using Nebula.Core.Interactions;
using Nebula.Core.Operations;
using Nebula.Core.Safety;
using Nebula.Services.Identity;

namespace Nebula.Agent.Test;

public sealed class AgentRunBackgroundServiceTest
{
    [Fact]
    public async Task transient_heartbeat_failure_renews_deadline_without_restarting_the_runner()
    {
        var store = new Mock<IAgentRunStore>();
        var recovery = store.As<IAgentRunRecoveryStore>();
        var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var renewed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        recovery.Setup(r => r.RefreshRunsAsync(It.IsAny<Guid[]>(), It.IsAny<CancellationToken>()))
            .Returns<Guid[], CancellationToken>((ids, _) =>
            {
                if (started.Task.IsCompleted && Interlocked.Increment(ref calls) == 1)
                {
                    failed.TrySetResult();
                    throw new IOException("Temporary connection failure");
                }
                return Task.FromResult(ids.Length);
            });
        var persisted = new RecordingRunStore();
        store.Setup(s => s.SaveRunAsync(It.IsAny<AgentRun>(), It.IsAny<CancellationToken>()))
            .Returns<AgentRun, CancellationToken>(persisted.SaveRunAsync);
        store.Setup(s => s.GetRunAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns<Guid, CancellationToken>(persisted.GetRunAsync);
        var tick = new TaskCompletionSource<Action>(TaskCreationOptions.RunContinuationsAsynchronously);
        var deadline = new Mock<ITimer>();
        deadline.Setup(t => t.Change(TimeSpan.FromSeconds(60), Timeout.InfiniteTimeSpan))
            .Callback(() => renewed.TrySetResult()).Returns(true);
        var clock = new Mock<TimeProvider>();
        clock.SetupGet(c => c.TimestampFrequency).Returns(TimeSpan.TicksPerSecond);
        clock.Setup(c => c.CreateTimer(It.IsAny<TimerCallback>(), It.IsAny<object?>(),
                It.IsAny<TimeSpan>(), It.IsAny<TimeSpan>()))
            .Returns<TimerCallback, object?, TimeSpan, TimeSpan>((callback, state, due, _) =>
            {
                if (due == TimeSpan.FromSeconds(60))
                    return deadline.Object;
                tick.TrySetResult(() => callback(state));
                return Mock.Of<ITimer>();
            });
        var runner = new Mock<IAgentActionRunner>();
        runner.Setup(r => r.RunAsync(It.IsAny<AgentActionRunRequest>(),
                It.IsAny<IProgress<ConversationTurn>?>(), It.IsAny<CancellationToken>()))
            .Returns<AgentActionRunRequest, IProgress<ConversationTurn>?, CancellationToken>(
                async (request, _, token) =>
                {
                    started.SetResult();
                    await renewed.Task.WaitAsync(token);
                    return new ConversationTurn
                    {
                        ConversationId = request.ConversationId, RequestId = request.RequestId,
                        Prompt = request.Prompt, Mode = request.Mode, ModelName = request.ModelName,
                        ActionStatus = ActionExecutionStatus.Completed, Response = "Done"
                    };
                });
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAgentRunProcessing();
        services.AddSingleton(clock.Object);
        services.AddSingleton(store.Object);
        services.AddSingleton(runner.Object);
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var orchestrator = scope.ServiceProvider.GetRequiredService<IAgentRunOrchestrator>();
        var worker = provider.GetRequiredService<IHostedService>();
        await worker.StartAsync(CancellationToken.None);
        try
        {
            var id = await orchestrator.RunAsync(CreateRequest());
            var timeout = TimeSpan.FromSeconds(5);
            await started.Task.WaitAsync(timeout);
            var heartbeat = await tick.Task.WaitAsync(timeout);
            heartbeat();
            await failed.Task.WaitAsync(timeout);
            Assert.False(renewed.Task.IsCompleted);
            heartbeat();
            await renewed.Task.WaitAsync(timeout);
            Assert.IsType<AgentRunCompletedEvent>((await CollectUntilTerminalAsync(orchestrator, id)).Last());
            runner.Verify(r => r.RunAsync(It.IsAny<AgentActionRunRequest>(),
                It.IsAny<IProgress<ConversationTurn>?>(), It.IsAny<CancellationToken>()), Times.Once);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task missed_renewal_deadline_stops_running_tool_and_reports_failure()
    {
        var store = new Mock<IAgentRunStore>();
        store.As<IAgentRunRecoveryStore>()
            .Setup(value => value.RefreshRunsAsync(It.IsAny<Guid[]>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);
        var clock = new Mock<TimeProvider>();
        var expire = new TaskCompletionSource<Action>(TaskCreationOptions.RunContinuationsAsynchronously);
        clock.Setup(value => value.CreateTimer(It.IsAny<TimerCallback>(), It.IsAny<object?>(),
                It.IsAny<TimeSpan>(), It.IsAny<TimeSpan>()))
            .Returns<TimerCallback, object?, TimeSpan, TimeSpan>((callback, state, due, _) =>
            {
                if (due == TimeSpan.FromSeconds(60))
                    expire.TrySetResult(() => callback(state));
                return Mock.Of<ITimer>();
            });
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new Mock<IAgentActionRunner>();
        runner.Setup(value => value.RunAsync(It.IsAny<AgentActionRunRequest>(),
                It.IsAny<IProgress<ConversationTurn>?>(), It.IsAny<CancellationToken>()))
            .Returns<AgentActionRunRequest, IProgress<ConversationTurn>?, CancellationToken>(
                async (_, _, token) =>
                {
                    started.SetResult(token);
                    await Task.Delay(Timeout.Infinite, token);
                    throw new InvalidOperationException("Unexpected completion.");
                });
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAgentRunProcessing();
        services.AddSingleton(clock.Object);
        services.AddSingleton(store.Object);
        services.AddSingleton(runner.Object);
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var orchestrator = scope.ServiceProvider.GetRequiredService<IAgentRunOrchestrator>();
        var worker = provider.GetRequiredService<IHostedService>();
        await worker.StartAsync(CancellationToken.None);
        try
        {
            var id = await orchestrator.RunAsync(CreateRequest());
            var token = await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(token.IsCancellationRequested);
            (await expire.Task.WaitAsync(TimeSpan.FromSeconds(5)))();
            var events = await CollectUntilTerminalAsync(orchestrator, id);
            var failure = Assert.IsType<AgentRunFailedEvent>(events.Last());
            Assert.Contains("heartbeat", failure.ErrorMessage);
            Assert.True(token.IsCancellationRequested);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task recovered_queued_run_must_not_reach_the_runner()
    {
        var store = new Mock<IAgentRunStore>();
        var recovery = store.As<IAgentRunRecoveryStore>();
        recovery.Setup(value => value.RefreshRunsAsync(It.IsAny<Guid[]>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(0);
        var runner = new Mock<IAgentActionRunner>();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAgentRunProcessing();
        services.AddSingleton(store.Object);
        services.AddSingleton(runner.Object);
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var orchestrator = scope.ServiceProvider.GetRequiredService<IAgentRunOrchestrator>();
        var id = await orchestrator.RunAsync(CreateRequest());
        var worker = provider.GetRequiredService<IHostedService>();
        await worker.StartAsync(CancellationToken.None);
        try
        {
            var events = await CollectUntilTerminalAsync(orchestrator, id);
            Assert.IsType<AgentRunFailedEvent>(events.Last());
            runner.Verify(value => value.RunAsync(It.IsAny<AgentActionRunRequest>(),
                It.IsAny<IProgress<ConversationTurn>?>(), It.IsAny<CancellationToken>()), Times.Never);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task completion_requires_a_persisted_result_when_a_store_is_configured(bool failSave)
    {
        var store = new RecordingRunStore { RejectCompletion = failSave };
        var runner = new Mock<IAgentActionRunner>();
        var request = CreateRequest();
        runner.Setup(value => value.RunAsync(It.IsAny<AgentActionRunRequest>(),
                It.IsAny<IProgress<ConversationTurn>?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConversationTurn
            {
                ConversationId = request.ConversationId,
                RequestId = request.RequestId,
                Prompt = request.Prompt,
                Mode = request.Mode,
                ModelName = "test-model",
                Response = "Verified files",
                ActionStatus = ActionExecutionStatus.Completed
            });
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAgentRunProcessing();
        services.AddSingleton<IAgentRunStore>(store);
        services.AddScoped(_ => runner.Object);
        await using var provider = services.BuildServiceProvider();
        var worker = provider.GetRequiredService<IHostedService>();
        await worker.StartAsync(CancellationToken.None);
        try
        {
            using var scope = provider.CreateScope();
            var orchestrator = scope.ServiceProvider.GetRequiredService<IAgentRunOrchestrator>();
            var id = await orchestrator.RunAsync(request);
            var events = await CollectUntilTerminalAsync(orchestrator, id);
            var saved = await store.GetRunAsync(id);
            if (failSave)
            {
                Assert.IsType<AgentRunFailedEvent>(events.Last());
                Assert.Equal("Failed", saved!.Status);
            }
            else
            {
                Assert.IsType<AgentRunCompletedEvent>(events.Last());
                Assert.Equal("Verified files", saved!.Response);
            }
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task failed_run_must_be_persisted_as_failed()
    {
        var runStore = new RecordingRunStore();
        var presenceStore = new InMemoryNebulaStateStore();
        var runner = new Mock<IAgentActionRunner>();
        runner
            .Setup(value => value.RunAsync(
                It.IsAny<AgentActionRunRequest>(),
                It.IsAny<IProgress<ConversationTurn>?>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException(
                "The request was canceled due to the configured HttpClient.Timeout of 300 seconds elapsing."));

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAgentRunProcessing();
        services.AddSingleton<IAgentRunStore>(runStore);
        services.AddSingleton<INebulaStateStore>(presenceStore);
        services.AddScoped<NebulaIdentityService>();
        services.AddScoped(_ => runner.Object);

        await using var provider = services.BuildServiceProvider();
        var worker = provider.GetRequiredService<IHostedService>();
        await worker.StartAsync(CancellationToken.None);

        try
        {
            using var scope = provider.CreateScope();
            var orchestrator = scope.ServiceProvider.GetRequiredService<IAgentRunOrchestrator>();
            var runId = await orchestrator.RunAsync(CreateRequest());

            var events = await CollectUntilTerminalAsync(orchestrator, runId);

            Assert.Contains(events, evt => evt is AgentRunFailedEvent);
            var saved = await WaitForStatusAsync(runStore, runId, "Failed");
            Assert.NotNull(saved.FinishedAt);
            Assert.False(saved.IsCancelled);
            Assert.Contains("HttpClient.Timeout", saved.Response);
            Assert.Equal(NebulaPresenceStatus.Blocked, (await presenceStore.GetPresenceAsync())?.Status);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task cancelled_run_must_be_persisted_as_cancelled()
    {
        var runStore = new RecordingRunStore();
        var presenceStore = new InMemoryNebulaStateStore();
        var runner = new Mock<IAgentActionRunner>();
        runner
            .Setup(value => value.RunAsync(
                It.IsAny<AgentActionRunRequest>(),
                It.IsAny<IProgress<ConversationTurn>?>(),
                It.IsAny<CancellationToken>()))
            .Returns<AgentActionRunRequest, IProgress<ConversationTurn>?, CancellationToken>(
                async (_, _, cancellationToken) =>
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                    throw new InvalidOperationException("unreachable");
                });

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAgentRunProcessing();
        services.AddSingleton<IAgentRunStore>(runStore);
        services.AddSingleton<INebulaStateStore>(presenceStore);
        services.AddScoped<NebulaIdentityService>();
        services.AddScoped(_ => runner.Object);

        await using var provider = services.BuildServiceProvider();
        var worker = provider.GetRequiredService<IHostedService>();
        await worker.StartAsync(CancellationToken.None);

        try
        {
            using var scope = provider.CreateScope();
            var orchestrator = scope.ServiceProvider.GetRequiredService<IAgentRunOrchestrator>();
            using var cancellation = new CancellationTokenSource();
            var runId = await orchestrator.RunAsync(
                CreateRequest(),
                cancellation.Token);

            var eventsTask = CollectUntilTerminalAsync(orchestrator, runId);
            await Task.Delay(100);
            cancellation.Cancel();
            var events = await eventsTask;

            Assert.Contains(events, evt => evt is AgentRunCancelledEvent);
            var saved = await WaitForStatusAsync(runStore, runId, "Cancelled");
            Assert.True(saved.IsCancelled);
            Assert.NotNull(saved.FinishedAt);
            Assert.Equal(NebulaPresenceStatus.Idle, (await presenceStore.GetPresenceAsync())?.Status);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task worker_shutdown_must_persist_offline_presence()
    {
        var presenceStore = new InMemoryNebulaStateStore();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAgentRunProcessing();
        services.AddSingleton<INebulaStateStore>(presenceStore);
        services.AddScoped<NebulaIdentityService>();

        await using var provider = services.BuildServiceProvider();
        var worker = provider.GetRequiredService<IHostedService>();
        await worker.StartAsync(CancellationToken.None);
        await worker.StopAsync(CancellationToken.None);

        var presence = await presenceStore.GetPresenceAsync();
        Assert.Equal(NebulaPresenceStatus.Offline, presence?.Status);
        Assert.Contains("stopped", presence?.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task returned_failed_turn_must_publish_failed_event()
    {
        var runStore = new RecordingRunStore();
        var runner = new Mock<IAgentActionRunner>();
        runner
            .Setup(value => value.RunAsync(
                It.IsAny<AgentActionRunRequest>(),
                It.IsAny<IProgress<ConversationTurn>?>(),
                It.IsAny<CancellationToken>()))
            .Returns<AgentActionRunRequest, IProgress<ConversationTurn>?, CancellationToken>(
                (request, _, _) => Task.FromResult(new ConversationTurn
                {
                    ConversationId = request.ConversationId,
                    RequestId = request.RequestId,
                    Prompt = request.Prompt,
                    Mode = InteractionMode.Agent,
                    ModelName = "test-model",
                    Response = "The build failed.",
                    ActionStatus = ActionExecutionStatus.Failed,
                    IsCancelled = false
                }));

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAgentRunProcessing();
        services.AddSingleton<IAgentRunStore>(runStore);
        services.AddScoped(_ => runner.Object);

        await using var provider = services.BuildServiceProvider();
        var worker = provider.GetRequiredService<IHostedService>();
        await worker.StartAsync(CancellationToken.None);

        try
        {
            using var scope = provider.CreateScope();
            var orchestrator = scope.ServiceProvider.GetRequiredService<IAgentRunOrchestrator>();
            var runId = await orchestrator.RunAsync(CreateRequest());

            var events = await CollectUntilTerminalAsync(orchestrator, runId);

            Assert.Contains(events, evt => evt is AgentRunFailedEvent);
            Assert.DoesNotContain(events, evt => evt is AgentRunCompletedEvent);
            var saved = await WaitForStatusAsync(runStore, runId, "Failed");
            Assert.False(saved.IsCancelled);
            Assert.Equal("The build failed.", saved.Response);
            Assert.NotNull(saved.FinishedAt);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task returned_cancelled_turn_must_publish_cancelled_event_with_final_turn()
    {
        var runStore = new RecordingRunStore();
        var runner = new Mock<IAgentActionRunner>();
        runner
            .Setup(value => value.RunAsync(
                It.IsAny<AgentActionRunRequest>(),
                It.IsAny<IProgress<ConversationTurn>?>(),
                It.IsAny<CancellationToken>()))
            .Returns<AgentActionRunRequest, IProgress<ConversationTurn>?, CancellationToken>(
                (request, _, _) => Task.FromResult(new ConversationTurn
                {
                    ConversationId = request.ConversationId,
                    RequestId = request.RequestId,
                    Prompt = request.Prompt,
                    Mode = InteractionMode.Agent,
                    ModelName = "test-model",
                    Response = "Cancelled by the user.",
                    ActionStatus = ActionExecutionStatus.Cancelled,
                    IsCancelled = true
                }));

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAgentRunProcessing();
        services.AddSingleton<IAgentRunStore>(runStore);
        services.AddScoped(_ => runner.Object);

        await using var provider = services.BuildServiceProvider();
        var worker = provider.GetRequiredService<IHostedService>();
        await worker.StartAsync(CancellationToken.None);

        try
        {
            using var scope = provider.CreateScope();
            var orchestrator = scope.ServiceProvider.GetRequiredService<IAgentRunOrchestrator>();
            var runId = await orchestrator.RunAsync(CreateRequest());

            var events = await CollectUntilTerminalAsync(orchestrator, runId);

            var cancelled = Assert.Single(events.OfType<AgentRunCancelledEvent>());
            Assert.NotNull(cancelled.FinalTurn);
            Assert.DoesNotContain(events, evt => evt is AgentRunCompletedEvent);
            var saved = await WaitForStatusAsync(runStore, runId, "Cancelled");
            Assert.True(saved.IsCancelled);
            Assert.Equal("Cancelled by the user.", saved.Response);
            Assert.NotNull(saved.FinishedAt);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task startup_must_mark_interrupted_running_runs_as_failed()
    {
        var staleRun = new AgentRun(
            Id: Guid.NewGuid(),
            ConversationId: Guid.NewGuid(),
            RequestId: Guid.NewGuid(),
            Prompt: "Old task",
            ModelName: "test-model",
            Status: "Running",
            StartedAt: DateTimeOffset.UtcNow.AddHours(-2),
            FinishedAt: null,
            Response: null,
            IsCancelled: false,
            Steps: [],
            CurrentPlan: "",
            Artifacts: [],
            Approvals: [],
            WorkspaceRoot: "/tmp/nebula-test");

        var runStore = new RecordingRunStore
        {
            StaleRunningRuns = [staleRun]
        };

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAgentRunProcessing();
        services.AddSingleton<IAgentRunStore>(runStore);
        services.AddScoped(_ => new Mock<IAgentActionRunner>().Object);

        await using var provider = services.BuildServiceProvider();
        var worker = provider.GetRequiredService<IHostedService>();
        await worker.StartAsync(CancellationToken.None);

        try
        {
            var saved = await WaitForStatusAsync(runStore, staleRun.Id, "Failed");
            Assert.NotNull(saved.FinishedAt);
            Assert.Contains("restarted", saved.Response);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task queued_run_can_be_cancelled_before_execution(bool viaToken)
    {
        var runStore = new RecordingRunStore();
        var runner = new Mock<IAgentActionRunner>();
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var callCount = 0;
        runner
            .Setup(value => value.RunAsync(
                It.IsAny<AgentActionRunRequest>(),
                It.IsAny<IProgress<ConversationTurn>?>(),
                It.IsAny<CancellationToken>()))
            .Returns<AgentActionRunRequest, IProgress<ConversationTurn>?, CancellationToken>(
                async (request, _, _) =>
                {
                    if (Interlocked.Increment(ref callCount) == 1)
                    {
                        firstStarted.SetResult();
                        await releaseFirst.Task;
                    }

                    return new ConversationTurn
                    {
                        ConversationId = request.ConversationId,
                        RequestId = request.RequestId,
                        Prompt = request.Prompt,
                        Mode = InteractionMode.Agent,
                        ModelName = "test-model",
                        Response = "Completed.",
                        ActionStatus = ActionExecutionStatus.Completed
                    };
                });

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAgentRunProcessing();
        services.AddSingleton<IAgentRunStore>(runStore);
        services.AddScoped(_ => runner.Object);

        await using var provider = services.BuildServiceProvider();
        var worker = provider.GetRequiredService<AgentRunBackgroundService>();
        await worker.StartAsync(CancellationToken.None);

        try
        {
            using var scope = provider.CreateScope();
            var orchestrator = scope.ServiceProvider.GetRequiredService<IAgentRunOrchestrator>();
            var firstRunId = await orchestrator.RunAsync(CreateRequest());
            await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

            using var cancellation = new CancellationTokenSource();
            var queuedRunId = await orchestrator.RunAsync(CreateRequest(), cancellation.Token);
            if (viaToken)
            {
                cancellation.Cancel();
            }
            else
            {
                worker.Cancel(queuedRunId);
            }
            releaseFirst.SetResult();

            await WaitForStatusAsync(runStore, firstRunId, "Completed");
            var queued = await WaitForStatusAsync(runStore, queuedRunId, "Cancelled");

            Assert.True(queued.IsCancelled);
            Assert.Equal(1, callCount);
        }
        finally
        {
            releaseFirst.TrySetResult();
            await worker.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task shutdown_marks_remaining_queue_cancelled_without_invoking_a_runner()
    {
        var store = new RecordingRunStore();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAgentRunProcessing();
        services.AddSingleton<IAgentRunStore>(store);
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var worker = provider.GetRequiredService<AgentRunBackgroundService>();
        var orchestrator = scope.ServiceProvider.GetRequiredService<IAgentRunOrchestrator>();
        var id = await orchestrator.RunAsync(CreateRequest());
        await worker.StopAsync(CancellationToken.None);
        Assert.Equal("Cancelled", (await store.GetRunAsync(id))!.Status);
        var events = await CollectUntilTerminalAsync(orchestrator, id);
        Assert.IsType<AgentRunCancelledEvent>(Assert.Single(events));
        Assert.False(worker.Cancel(id));
    }

    [Fact]
    public async Task full_queue_applies_cancellable_backpressure()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAgentRunProcessing();
        await using var provider = services.BuildServiceProvider();
        var worker = provider.GetRequiredService<AgentRunBackgroundService>();
        for (var index = 0; index < 64; index++)
        {
            var item = new AgentRunWorkItem(Guid.NewGuid(), CreateRequest(), CancellationToken.None);
            await worker.EnqueueAsync(item);
        }

        using var cancellation = new CancellationTokenSource();
        var overflow = new AgentRunWorkItem(Guid.NewGuid(), CreateRequest(), cancellation.Token);
        var waiting = worker.EnqueueAsync(overflow, cancellation.Token).AsTask();
        Assert.False(waiting.IsCompleted);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        Assert.False(worker.Cancel(overflow.RunId));
    }

    private static AgentActionRunRequest CreateRequest()
    {
        return new AgentActionRunRequest
        {
            ConversationId = Guid.NewGuid(),
            RequestId = Guid.NewGuid(),
            Prompt = "Create the calculator files.",
            Mode = InteractionMode.Agent,
            ModelName = "test-model",
            WorkspaceRoot = Path.Combine(
                Path.GetTempPath(),
                $"nebula-background-{Guid.NewGuid():N}")
        };
    }

    private static async Task<List<AgentRunEvent>> CollectUntilTerminalAsync(
        IAgentRunOrchestrator orchestrator,
        Guid runId)
    {
        var events = new List<AgentRunEvent>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await foreach (var evt in orchestrator.SubscribeAsync(runId, timeout.Token))
        {
            events.Add(evt);
            if (evt is AgentRunCompletedEvent or AgentRunFailedEvent or AgentRunCancelledEvent)
            {
                break;
            }
        }

        return events;
    }

    private static async Task<AgentRun> WaitForStatusAsync(
        RecordingRunStore store,
        Guid runId,
        string status)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var run = await store.GetRunAsync(runId);
            if (run?.Status == status)
            {
                return run;
            }

            await Task.Delay(25);
        }

        var last = await store.GetRunAsync(runId);
        Assert.Fail(
            $"Run {runId} did not reach status {status}. Last status: {last?.Status ?? "missing"}.");
        return last!;
    }

    private sealed class RecordingRunStore : IAgentRunStore
    {
        public bool RejectCompletion { get; init; }
        private readonly Dictionary<Guid, AgentRun> _runs = [];

        public IReadOnlyList<AgentRun> StaleRunningRuns { get; set; } = [];

        public Task SaveRunAsync(
            AgentRun run,
            CancellationToken cancellationToken = default)
        {
            if (RejectCompletion && run.Status == "Completed")
            {
                throw new IOException("Completion write failed.");
            }

            _runs[run.Id] = run;
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<AgentRun>> GetRunsAsync(
            int limit = 20,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<IReadOnlyList<AgentRun>>(
                _runs.Values.OrderByDescending(run => run.StartedAt).Take(limit).ToList());
        }

        public Task<AgentRun?> GetRunAsync(
            Guid runId,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(_runs.GetValueOrDefault(runId));
        }

        public Task<IReadOnlyList<AgentRun>> GetUnfinishedRunsAsync(
            Guid conversationId,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<IReadOnlyList<AgentRun>>(
                _runs.Values
                    .Where(run => run.ConversationId == conversationId &&
                                  run.FinishedAt is null)
                    .ToList());
        }

        public Task<IReadOnlyList<AgentRun>> GetInterruptedRunsAsync(
            CancellationToken cancellationToken = default)
        {
            var running = StaleRunningRuns
                .Concat(_runs.Values.Where(run =>
                    AgentRunStates.IsInterruptedCandidate(run.Status) &&
                    run.FinishedAt is null))
                .GroupBy(run => run.Id)
                .Select(group => group.First())
                .ToList();
            return Task.FromResult<IReadOnlyList<AgentRun>>(running);
        }

        public Task<Guid?> GetRunIdByStepIdAsync(
            Guid stepId,
            CancellationToken cancellationToken = default)
        {
            var run = _runs.Values.FirstOrDefault(
                value => value.Steps.Any(step => step.Id == stepId));
            return Task.FromResult(run?.Id);
        }

        public Task<IReadOnlyList<AgentRun>> GetRunsByConversationAsync(
            Guid conversationId,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<IReadOnlyList<AgentRun>>(
                _runs.Values
                    .Where(run => run.ConversationId == conversationId)
                    .OrderByDescending(run => run.StartedAt)
                    .Take(10)
                    .ToList());
        }

        public Task<IReadOnlyList<AgentRun>> GetRunsByParentAsync(
            Guid parentRunId,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<IReadOnlyList<AgentRun>>(
                _runs.Values
                    .Where(run => run.ParentRunId == parentRunId)
                    .OrderByDescending(run => run.StartedAt)
                    .Take(20)
                    .ToList());
        }

        public Task<AgentArtifactRecord?> GetArtifactAsync(
            Guid artifactId,
            CancellationToken cancellationToken = default)
        {
            var artifact = _runs.Values
                .SelectMany(run => run.Artifacts ?? [])
                .FirstOrDefault(value => value.Id == artifactId);
            return Task.FromResult(artifact);
        }
    }
}
