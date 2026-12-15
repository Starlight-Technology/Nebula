using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;

using Nebula.Agent;
using Nebula.Agent.Application;
using Nebula.Agent.Application.Events;
using Nebula.Agent.Infrastructure.Events;
using Nebula.Agent.Infrastructure.Execution;
using Nebula.Core.Agent;
using Nebula.Core.Interactions;
using Nebula.Core.Operations;
using Nebula.Core.Projects;
using Nebula.Core.Safety;

namespace Nebula.Agent.Test;

public sealed class AgentRunProcessingRegistrationTest
{
    [Fact]
    public void add_agent_run_processing_must_share_the_queue_and_hosted_worker_instance()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAgentRunProcessing();

        using var provider = services.BuildServiceProvider();
        var queue = provider.GetRequiredService<IAgentRunQueue>();
        var hostedService = Assert.Single(provider.GetServices<IHostedService>());

        Assert.Same(queue, hostedService);
        Assert.IsType<AgentRunBackgroundService>(queue);
    }

    [Fact]
    public async Task run_async_must_scope_default_workspace_to_conversation()
    {
        AgentRunWorkItem? capturedWorkItem = null;
        var queue = new Mock<IAgentRunQueue>();
        queue
            .Setup(runQueue => runQueue.EnqueueAsync(
                It.IsAny<AgentRunWorkItem>(),
                It.IsAny<CancellationToken>()))
            .Callback<AgentRunWorkItem, CancellationToken>(
                (workItem, _) => capturedWorkItem = workItem)
            .Returns(ValueTask.CompletedTask);

        using var publisher = new ChannelAgentRunEventPublisher();
        var orchestrator = new AgentRunOrchestrator(queue.Object, publisher);
        var conversationId = Guid.NewGuid();
        var request = new AgentActionRunRequest
        {
            ConversationId = conversationId,
            RequestId = Guid.NewGuid(),
            Prompt = "List the files.",
            Mode = InteractionMode.Agent,
            ModelName = "test-model"
        };

        await orchestrator.RunAsync(request);

        Assert.NotNull(capturedWorkItem);
        var expectedRoot = ReferenceWorkspace.Resolve(null, conversationId).Root;
        Assert.Equal(expectedRoot, request.WorkspaceRoot);
        Assert.Equal(expectedRoot, capturedWorkItem.Request.WorkspaceRoot);
        Assert.NotEqual(ReferenceWorkspace.Resolve(null).Root, expectedRoot);
    }

    [Fact]
    public async Task run_async_must_preserve_explicit_workspace()
    {
        AgentRunWorkItem? capturedWorkItem = null;
        var queue = new Mock<IAgentRunQueue>();
        queue
            .Setup(runQueue => runQueue.EnqueueAsync(
                It.IsAny<AgentRunWorkItem>(),
                It.IsAny<CancellationToken>()))
            .Callback<AgentRunWorkItem, CancellationToken>(
                (workItem, _) => capturedWorkItem = workItem)
            .Returns(ValueTask.CompletedTask);

        using var publisher = new ChannelAgentRunEventPublisher();
        var orchestrator = new AgentRunOrchestrator(queue.Object, publisher);
        var explicitRoot = Path.Combine(
            Path.GetTempPath(),
            $"nebula-explicit-{Guid.NewGuid():N}");
        var request = new AgentActionRunRequest
        {
            ConversationId = Guid.NewGuid(),
            RequestId = Guid.NewGuid(),
            Prompt = "List the files.",
            Mode = InteractionMode.Agent,
            ModelName = "test-model",
            WorkspaceRoot = explicitRoot
        };

        await orchestrator.RunAsync(request);

        Assert.NotNull(capturedWorkItem);
        Assert.Equal(Path.GetFullPath(explicitRoot), request.WorkspaceRoot);
        Assert.Equal(
            Path.GetFullPath(explicitRoot),
            capturedWorkItem.Request.WorkspaceRoot);
    }

    [Fact]
    public async Task run_approved_command_must_reuse_conversation_request_and_workspace()
    {
        AgentRunWorkItem? capturedWorkItem = null;
        var queue = new Mock<IAgentRunQueue>();
        queue
            .Setup(runQueue => runQueue.EnqueueAsync(
                It.IsAny<AgentRunWorkItem>(),
                It.IsAny<CancellationToken>()))
            .Callback<AgentRunWorkItem, CancellationToken>(
                (workItem, _) => capturedWorkItem = workItem)
            .Returns(ValueTask.CompletedTask);

        var parentRunId = Guid.NewGuid();
        var stepId = Guid.NewGuid();
        var savedRuns = new List<AgentRun>();
        var store = new Mock<IAgentRunStore>();
        store
            .Setup(runStore => runStore.SaveRunAsync(
                It.IsAny<AgentRun>(),
                It.IsAny<CancellationToken>()))
            .Callback<AgentRun, CancellationToken>(
                (run, _) => savedRuns.Add(run))
            .Returns(Task.CompletedTask);
        store
            .Setup(runStore => runStore.GetRunIdByStepIdAsync(
                stepId,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(parentRunId);

        using var publisher = new ChannelAgentRunEventPublisher();
        var orchestrator = new AgentRunOrchestrator(
            queue.Object,
            publisher,
            store.Object);

        var conversationId = Guid.NewGuid();
        var requestId = Guid.NewGuid();
        var command = new CommandExecution
        {
            StepId = stepId,
            Objective = "Create index.html",
            OperationKind = OperationKind.PlannedPatch,
            TargetPath = "/tmp/nebula-workspace",
            WorkingDirectory = "/tmp/nebula-workspace",
            PlannedFiles =
            [
                new PlannedPatchFile("index.html", "<html></html>")
            ]
        };

        var runId = await orchestrator.RunApprovedCommandAsync(
            command,
            ApprovalScope.Once,
            conversationId,
            requestId,
            CancellationToken.None);

        Assert.NotNull(capturedWorkItem);
        Assert.Equal(runId, capturedWorkItem.RunId);
        Assert.Equal(conversationId, capturedWorkItem.Request.ConversationId);
        Assert.Equal(requestId, capturedWorkItem.Request.RequestId);
        Assert.Equal(runId, capturedWorkItem.Request.RunId);
        Assert.Equal(parentRunId, capturedWorkItem.Request.ParentRunId);
        Assert.Equal(
            "/tmp/nebula-workspace",
            capturedWorkItem.Request.WorkspaceRoot);
        Assert.Equal(10, capturedWorkItem.Request.MaxSteps);
        Assert.Equal(2, capturedWorkItem.Request.MaxRetriesPerStep);

        var savedRun = Assert.Single(savedRuns);
        Assert.Equal(runId, savedRun.Id);
        Assert.Equal(conversationId, savedRun.ConversationId);
        Assert.Equal(requestId, savedRun.RequestId);
        Assert.Equal(parentRunId, savedRun.ParentRunId);
        Assert.Equal(
            "/tmp/nebula-workspace",
            savedRun.WorkspaceRoot);
    }

    [Fact]
    public async Task replay_and_global_queue_retain_recent_events_and_the_terminal_result()
    {
        using var publisher = new ChannelAgentRunEventPublisher();
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        for (var i = 0; i < 2048; i++)
        {
            publisher.Publish(new AgentRunCommandOutputEvent(id, now, i, 1, "output", false));
        }
        var terminal = new AgentRunCancelledEvent(id, now);
        publisher.Publish(terminal);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var replay = new List<AgentRunEvent>();
        await foreach (var item in publisher.Subscribe(id, timeout.Token))
        {
            replay.Add(item);
            if (item == terminal)
            {
                break;
            }
        }

        Assert.Equal(256, replay.Count);
        Assert.Equal(1793, replay.First().Step);
        Assert.Same(terminal, replay.Last());
        publisher.Dispose();
        var global = new List<AgentRunEvent>();
        await foreach (var item in publisher.SubscribeAll(timeout.Token))
        {
            global.Add(item);
        }

        Assert.Equal(512, global.Count);
        Assert.Same(terminal, global.Last());
        Assert.Equal(1537, publisher.DroppedGlobalEvents);
    }

    [Fact]
    public async Task slow_subscriber_receives_the_terminal_event_and_then_stops()
    {
        using var publisher = new ChannelAgentRunEventPublisher();
        var id = Guid.NewGuid();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        await using var reader = publisher.Subscribe(id, timeout.Token).GetAsyncEnumerator();
        publisher.Publish(new AgentRunCommandOutputEvent(id, DateTimeOffset.UtcNow, 0, 1, "start", false));
        Assert.True(await reader.MoveNextAsync());
        for (var i = 0; i < 300; i++)
        {
            publisher.Publish(new AgentRunCommandOutputEvent(id, DateTimeOffset.UtcNow, i, 1, "output", false));
        }
        publisher.Publish(new AgentRunCancelledEvent(id, DateTimeOffset.UtcNow));
        AgentRunEvent? last = null;
        while (await reader.MoveNextAsync())
        {
            last = reader.Current;
        }
        Assert.IsType<AgentRunCancelledEvent>(last);
        Assert.Equal(45, publisher.DroppedSubscriberEvents);
    }

    [Fact]
    public async Task active_subscription_ends_cleanly_when_publisher_is_disposed()
    {
        using var publisher = new ChannelAgentRunEventPublisher();
        var id = Guid.NewGuid();
        await using var reader = publisher.Subscribe(id).GetAsyncEnumerator();
        var next = reader.MoveNextAsync().AsTask();
        publisher.Dispose();
        Assert.False(await next.WaitAsync(TimeSpan.FromSeconds(3)));
    }

    [Fact]
    public async Task event_publisher_must_replay_plan_and_completion_published_before_subscription()
    {
        using var publisher = new ChannelAgentRunEventPublisher();
        var runId = Guid.NewGuid();
        var planEvent = new AgentRunPlanUpdatedEvent(
            runId,
            DateTimeOffset.UtcNow,
            [new AgentPlanStep { Id = 1, Description = "Read status" }]);
        var completedTurn = new ConversationTurn
        {
            ConversationId = Guid.NewGuid(),
            RequestId = Guid.NewGuid(),
            Prompt = "Read the project status.",
            Mode = Nebula.Core.Interactions.InteractionMode.Agent,
            Response = "Project status read.",
            ActionStatus = ActionExecutionStatus.Completed
        };
        var completedEvent = new AgentRunCompletedEvent(
            runId,
            DateTimeOffset.UtcNow,
            completedTurn);
        publisher.Publish(planEvent);
        publisher.Publish(completedEvent);

        var events = new List<AgentRunEvent>();
        await foreach (var evt in publisher.Subscribe(runId))
        {
            events.Add(evt);
            if (evt is AgentRunCompletedEvent)
            {
                break;
            }
        }

        Assert.Equal([planEvent, completedEvent], events);
    }

    [Fact]
    public async Task intermediate_blocked_progress_must_not_publish_terminal_events()
    {
        var finalTurn = new ConversationTurn
        {
            ConversationId = Guid.NewGuid(),
            RequestId = Guid.NewGuid(),
            Prompt = "List the files in the current directory.",
            Mode = InteractionMode.Agent,
            Response = "The files were listed.",
            ActionStatus = ActionExecutionStatus.Completed
        };
        var runnerMock = new Mock<IAgentActionRunner>();
        runnerMock
            .Setup(runner => runner.RunAsync(
                It.IsAny<AgentActionRunRequest>(),
                It.IsAny<IProgress<ConversationTurn>?>(),
                It.IsAny<CancellationToken>()))
            .Returns<AgentActionRunRequest, IProgress<ConversationTurn>?, CancellationToken>(
                (request, progress, _) =>
                {
                    progress?.Report(new ConversationTurn
                    {
                        ConversationId = request.ConversationId,
                        RequestId = request.RequestId,
                        Prompt = request.Prompt,
                        Mode = InteractionMode.Agent,
                        Response = "The same command was already executed successfully.",
                        ActionStatus = ActionExecutionStatus.Blocked,
                        ActionEvents =
                        [
                            new ActionExecutionEvent
                            {
                                Kind = ActionExecutionEventKind.DeduplicationBlocked,
                                Status = ActionExecutionStatus.Blocked,
                                Title = "Repeated command blocked",
                                Message = "The same command was already executed successfully.",
                                IsError = true
                            }
                        ]
                    });
                    return Task.FromResult(finalTurn);
                });

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAgentRunProcessing();
        services.AddScoped<IAgentActionRunner>(_ => runnerMock.Object);

        await using var provider = services.BuildServiceProvider();
        var worker = provider.GetRequiredService<IHostedService>();
        await worker.StartAsync(CancellationToken.None);

        using (var scope = provider.CreateScope())
        {
            var orchestrator = scope.ServiceProvider.GetRequiredService<IAgentRunOrchestrator>();
            var runId = await orchestrator.RunAsync(new AgentActionRunRequest
            {
                ConversationId = finalTurn.ConversationId,
                RequestId = finalTurn.RequestId,
                Prompt = finalTurn.Prompt,
                Mode = InteractionMode.Agent,
                ModelName = "test-model"
            });

            var events = new List<AgentRunEvent>();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await foreach (var evt in orchestrator.SubscribeAsync(runId, timeout.Token))
            {
                events.Add(evt);
                if (evt is AgentRunCompletedEvent)
                {
                    break;
                }
            }

            Assert.DoesNotContain(events, evt => evt is AgentRunFailedEvent);
            Assert.DoesNotContain(events, evt => evt is AgentRunCancelledEvent);
            var completed = Assert.Single(events.OfType<AgentRunCompletedEvent>());
            Assert.Same(finalTurn, completed.FinalTurn);
        }

        await worker.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task shared_run_services_must_execute_enqueued_work_and_return_plan_events()
    {
        var finalTurn = new ConversationTurn
        {
            ConversationId = Guid.NewGuid(),
            RequestId = Guid.NewGuid(),
            Prompt = "Read the project status.",
            Mode = InteractionMode.Agent,
            Response = "Project status read.",
            ActionStatus = ActionExecutionStatus.Completed,
            CurrentPlan = "#1 [completed] [risk=low] Read status"
        };
        var runnerMock = new Mock<IAgentActionRunner>();
        runnerMock
            .Setup(runner => runner.RunAsync(
                It.IsAny<AgentActionRunRequest>(),
                It.IsAny<IProgress<ConversationTurn>?>(),
                It.IsAny<CancellationToken>()))
            .Returns<AgentActionRunRequest, IProgress<ConversationTurn>?, CancellationToken>(
                (request, progress, _) =>
                {
                    progress?.Report(new ConversationTurn
                    {
                        ConversationId = request.ConversationId,
                        RequestId = request.RequestId,
                        Prompt = request.Prompt,
                        Mode = InteractionMode.Agent,
                        Reasoning = "Reading status.",
                        ActionStatus = ActionExecutionStatus.Planning,
                        CurrentPlan = "#1 [pending] [risk=low] Read status"
                    });
                    return Task.FromResult(finalTurn);
                });

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAgentRunProcessing();
        services.AddScoped<IAgentActionRunner>(_ => runnerMock.Object);

        await using var provider = services.BuildServiceProvider();
        var worker = provider.GetRequiredService<IHostedService>();
        await worker.StartAsync(CancellationToken.None);

        Guid runId;
        using (var scope = provider.CreateScope())
        {
            var orchestrator = scope.ServiceProvider.GetRequiredService<IAgentRunOrchestrator>();
            runId = await orchestrator.RunAsync(new AgentActionRunRequest
            {
                ConversationId = finalTurn.ConversationId,
                RequestId = finalTurn.RequestId,
                Prompt = finalTurn.Prompt,
                Mode = InteractionMode.Agent,
                ModelName = "test-model"
            });

            var events = new List<AgentRunEvent>();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await foreach (var evt in orchestrator.SubscribeAsync(runId, timeout.Token))
            {
                events.Add(evt);
                if (evt is AgentRunCompletedEvent)
                {
                    break;
                }
            }

            Assert.Contains(events, evt => evt is AgentRunPlanUpdatedEvent);
            Assert.Contains(events, evt => evt is AgentRunCompletedEvent completed &&
                ReferenceEquals(completed.FinalTurn, finalTurn));
        }

        await worker.StopAsync(CancellationToken.None);
        runnerMock.Verify(runner => runner.RunAsync(
            It.IsAny<AgentActionRunRequest>(),
            It.IsAny<IProgress<ConversationTurn>?>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }
}
