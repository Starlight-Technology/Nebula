using Nebula.Agent.Application;
using Nebula.Core.Identity;
using Nebula.Core.Operations;
using Nebula.Services.Identity;

namespace Nebula.Agent.Test.Identity;

public sealed class NebulaEpisodeMemoryTest
{
    [Fact]
    public async Task completed_runs_must_be_saved_with_scope_provenance_and_redacted_content()
    {
        var store = new InMemoryNebulaEpisodeStore();
        var semanticStore = new InMemoryNebulaSemanticMemoryStore();
        var semanticMemory = new NebulaSemanticMemoryService(semanticStore, store);
        var procedureStore = new InMemoryNebulaProceduralMemoryStore();
        var procedureMemory = new NebulaProceduralMemoryService(procedureStore, store);
        var service = new NebulaEpisodeMemoryService(store, new TestLogger(), semanticMemory, procedureMemory);
        var conversationId = Guid.NewGuid();
        var requestId = Guid.NewGuid();
        var request = new AgentActionRunRequest
        {
            ConversationId = conversationId,
            RequestId = requestId,
            Prompt = "Use api_key=abcdef123456 to check the service.",
            WorkspaceRoot = Path.Combine(Path.GetTempPath(), "nebula-episode-test")
        };
        var turn = new ConversationTurn
        {
            ConversationId = conversationId,
            RequestId = requestId,
            Prompt = request.Prompt,
            Response = "Completed without exposing authorization=Bearer abcdefghijklmnop.",
            ActionStatus = ActionExecutionStatus.Completed,
            Commands = [new CommandExecution
            {
                OperationKind = OperationKind.TerminalCommand,
                Objective = "Run the verification",
                Run = "dotnet test",
                ExitCode = 0,
                Executed = true
            }],
            Evidence = [new ExecutionEvidence(
                Guid.NewGuid(), requestId, Guid.NewGuid(), OperationKind.TerminalCommand,
                "dotnet test", null, "test-hash", true, 0, "passed", string.Empty, true, DateTimeOffset.UtcNow)]
        };

        await service.TryRecordCompletedRunAsync("user-one", request, turn);
        await service.TryRecordCompletedRunAsync("user-one", request, turn);

        var episode = Assert.Single(await store.GetRecentAsync("user-one", conversationId));
        Assert.Equal(requestId, episode.Id);
        Assert.Equal(conversationId, episode.ConversationId);
        Assert.Equal(requestId, episode.RunId);
        Assert.Equal(Path.GetFullPath(request.WorkspaceRoot), episode.Workspace);
        Assert.Equal("user,nebula", string.Join(',', episode.Participants));
        Assert.Equal("agent-run:" + requestId.ToString("N"), episode.Provenance);
        Assert.DoesNotContain("abcdef123456", episode.Objective);
        Assert.DoesNotContain("abcdefghijklmnop", episode.Outcome);
        Assert.Equal(1d, episode.Confidence);
        Assert.True(episode.ExpiresAt > episode.OccurredAt);
        Assert.Null(await store.GetAsync("another-user", episode.Id));
        var semanticProposal = Assert.Single(await semanticMemory.GetProposalsAsync("user-one"));
        Assert.Equal(episode.Id, semanticProposal.SourceEpisodeId);
        Assert.Equal(NebulaSemanticMemoryStatus.Proposed, semanticProposal.Status);
        var proceduralProposal = Assert.Single(await procedureMemory.GetReviewQueueAsync("user-one"));
        Assert.Equal(episode.Id, Assert.Single(proceduralProposal.SourceEpisodeIds));
        Assert.Equal(NebulaProceduralMemoryStatus.Proposed, proceduralProposal.Status);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.SaveIfAbsentAsync(episode with { UserId = "another-user" }));
    }

    [Fact]
    public async Task dry_runs_and_non_completed_turns_must_not_become_episodes()
    {
        var store = new InMemoryNebulaEpisodeStore();
        var service = new NebulaEpisodeMemoryService(store, new TestLogger());
        var request = new AgentActionRunRequest
        {
            ConversationId = Guid.NewGuid(),
            RequestId = Guid.NewGuid(),
            Prompt = "Preview only",
            DryRun = true
        };

        await service.TryRecordCompletedRunAsync("user-one", request, new ConversationTurn
        {
            ConversationId = request.ConversationId,
            RequestId = request.RequestId,
            ActionStatus = ActionExecutionStatus.Completed,
            IsDryRun = true
        });
        request.DryRun = false;
        await service.TryRecordCompletedRunAsync("user-one", request, new ConversationTurn
        {
            ConversationId = request.ConversationId,
            RequestId = request.RequestId,
            ActionStatus = ActionExecutionStatus.Failed
        });

        Assert.Empty(await store.GetRecentAsync("user-one"));
    }

    [Fact]
    public async Task expired_episodes_must_be_hidden_and_removed_by_retention_cleanup()
    {
        var store = new InMemoryNebulaEpisodeStore();
        var occurredAt = DateTimeOffset.UtcNow.AddDays(-2);
        var episode = new NebulaAutobiographicalEpisode(
            Guid.NewGuid(), "user-one", Guid.NewGuid(), Guid.NewGuid(), occurredAt,
            "/tmp/workspace", "objective", "action", "observation", "outcome",
            ["user", "nebula"], [], 0.8, "test", occurredAt.AddDays(1));
        await store.SaveIfAbsentAsync(episode);

        Assert.Empty(await store.GetRecentAsync("user-one"));
        Assert.Null(await store.GetAsync("user-one", episode.Id));
        Assert.Equal(1, await store.DeleteExpiredAsync(DateTimeOffset.UtcNow));
    }

    private sealed class TestLogger : ILogger
    {
        public void Log(string message) { }
        public void LogError(string message) { }
    }
}
