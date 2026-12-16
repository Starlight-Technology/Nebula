using Microsoft.EntityFrameworkCore;
using Moq;
using Nebula.Agent.Application;
using Nebula.Agent.Application.Events;
using Nebula.Core.Agent;
using Nebula.Core.Operations;
using Nebula.Core.Safety;
using Nebula.Postgres.Context;

namespace Nebula.Agent.Test;

[Collection(nameof(PostgresTestDatabase))]
public sealed class PostgresApprovalReservationTest
{
    [PostgresFact]
    public async Task concurrent_approvals_and_restart_enqueue_only_once()
    {
        var options = new DbContextOptionsBuilder<PostgresContext>()
            .UseNpgsql(PostgresTestDatabase.ConnectionString).Options;
        using var workspace = new TempTestWorkspace();
        var parentId = Guid.NewGuid();
        var conversation = Guid.NewGuid();
        var path = Path.Combine(workspace.Path, "value.txt");
        var step = new AgentStepRecord(Guid.NewGuid(), parentId, 1, 1, OperationKind.FileRead,
            "Read value", $"read-file \"{path}\"", workspace.Path, path, null, false,
            DateTimeOffset.UtcNow, null, null, SafetyDecision: CommandSafetyDecisionType.AskApproval);
        await using (var initial = new PostgresContext(options))
        {
            await initial.Database.MigrateAsync();
            await new PostgresAgentRunStore(initial).SaveRunAsync(new AgentRun(parentId, conversation,
                Guid.NewGuid(), "Read value", "test", "AwaitingApproval", DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow, null, false, [step], WorkspaceRoot: workspace.Path));
        }

        await using (var restarted = new PostgresContext(options))
        {
            var store = new PostgresAgentRunStore(restarted);
            Assert.Null(await PendingReadApproval.FindAsync(store, parentId,
                Path.Combine(workspace.Path, "other"), CancellationToken.None));
            var pending = await PendingReadApproval.FindAsync(store, parentId, workspace.Path, CancellationToken.None);
            Assert.NotNull(pending);
            Assert.Equal(conversation, pending.ConversationId);
            Assert.Equal(step.Id, pending.Command.StepId);
            Assert.Equal(step.Command, pending.Command.Run);
            Assert.False(pending.Command.ApprovedByUser);
        }

        var queue = new Mock<IAgentRunQueue>();
        queue.Setup(q => q.EnqueueAsync(It.IsAny<AgentRunWorkItem>(), It.IsAny<CancellationToken>()))
            .Returns(ValueTask.CompletedTask);
        async Task<Guid?> Attempt(Guid conversationId, string target)
        {
            await using var context = new PostgresContext(options);
            var orchestrator = new AgentRunOrchestrator(queue.Object,
                Mock.Of<IAgentRunEventPublisher>(), new PostgresAgentRunStore(context));
            var command = new CommandExecution
            {
                StepId = step.Id, OperationKind = step.OperationKind, Objective = step.Objective,
                Run = step.Command!, WorkingDirectory = workspace.Path, TargetPath = target
            };
            try
            {
                return await orchestrator.RunApprovedCommandAsync(command, ApprovalScope.Once,
                    conversationId, Guid.NewGuid());
            }
            catch (ApprovalUnavailableException)
            {
                return null;
            }
        }

        Assert.Null(await Attempt(Guid.NewGuid(), path));
        Assert.Null(await Attempt(conversation, path + ".bak"));
        var attempts = await Task.WhenAll(Attempt(conversation, path), Attempt(conversation, path));
        var accepted = Assert.Single(attempts, id => id.HasValue);
        Assert.Null(await Attempt(conversation, path));
        await using var reopened = new PostgresContext(options);
        var finalStore = new PostgresAgentRunStore(reopened);
        Assert.Null(await PendingReadApproval.FindAsync(finalStore, parentId, workspace.Path, CancellationToken.None));
        var children = await finalStore.GetRunsByParentAsync(parentId);
        Assert.Equal(accepted, Assert.Single(children).Id);
        queue.Verify(q => q.EnqueueAsync(It.IsAny<AgentRunWorkItem>(), It.IsAny<CancellationToken>()), Times.Once);
    }
}
