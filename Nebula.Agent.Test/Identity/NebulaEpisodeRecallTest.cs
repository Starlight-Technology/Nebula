using Nebula.Agent.Application;
using Nebula.Core.Identity;
using Nebula.Services.Identity;

namespace Nebula.Agent.Test.Identity;

public sealed class NebulaEpisodeRecallTest
{
    [Fact]
    public async Task search_must_restrict_scope_and_rank_by_terms_recency_and_confidence()
    {
        var store = new InMemoryNebulaEpisodeStore();
        var service = new NebulaEpisodeRecallService(store);
        var userId = "operator-a";
        var conversationId = Guid.NewGuid();
        var workspace = Path.Combine(Path.GetTempPath(), "nebula-recall-workspace");
        var queryEpisode = MakeEpisode(userId, conversationId, workspace,
            "PostgreSQL migration restart check", DateTimeOffset.UtcNow.AddDays(-45), 0.65);
        var workspaceEpisode = MakeEpisode(userId, Guid.NewGuid(), workspace,
            "PostgreSQL migration restart check", DateTimeOffset.UtcNow.AddDays(-2), 0.95);
        var outsideWorkspace = MakeEpisode(userId, Guid.NewGuid(), Path.Combine(workspace, "other"),
            "PostgreSQL migration restart check", DateTimeOffset.UtcNow, 1);
        var otherUser = MakeEpisode("operator-b", conversationId, workspace,
            "PostgreSQL migration restart check", DateTimeOffset.UtcNow, 1);
        await store.SaveIfAbsentAsync(queryEpisode);
        await store.SaveIfAbsentAsync(workspaceEpisode);
        await store.SaveIfAbsentAsync(outsideWorkspace);
        await store.SaveIfAbsentAsync(otherUser);

        var results = await service.SearchAsync(
            userId, "postgres migration restart", conversationId, workspace);

        Assert.Equal(2, results.Count);
        Assert.Equal(workspaceEpisode.Id, results[0].Episode.Id);
        Assert.Equal(queryEpisode.Id, results[1].Episode.Id);
        Assert.Contains("mesmo workspace", results[0].Reasons);
        Assert.Contains("mesma conversa", results[1].Reasons);
        var promptContext = NebulaEpisodeRecallService.BuildPromptContext(results);
        Assert.Contains(workspaceEpisode.Provenance, promptContext);
        Assert.Contains("termos correspondentes", promptContext);
        Assert.Contains("verify against the current workspace", promptContext);
    }

    [Fact]
    public async Task search_must_return_no_results_without_matching_terms_or_scope()
    {
        var store = new InMemoryNebulaEpisodeStore();
        var service = new NebulaEpisodeRecallService(store);
        var episode = MakeEpisode("operator-a", Guid.NewGuid(), "/workspace/a",
            "PostgreSQL migration restart check", DateTimeOffset.UtcNow, 0.9);
        await store.SaveIfAbsentAsync(episode);

        Assert.Empty(await service.SearchAsync(
            "operator-a", "unrelated gardening memories", Guid.NewGuid(), "/workspace/b"));
        Assert.Empty(await service.SearchAsync(
            "operator-a", "postgres migration", Guid.NewGuid(), "/workspace/b"));
    }

    private static NebulaAutobiographicalEpisode MakeEpisode(
        string userId,
        Guid conversationId,
        string workspace,
        string objective,
        DateTimeOffset occurredAt,
        double confidence) => new(
        Guid.NewGuid(), userId, conversationId, Guid.NewGuid(), occurredAt,
        workspace, objective, "Applied the migration", "The table was created",
        "The PostgreSQL migration passed", ["user", "nebula"], ["evidence:123"],
        confidence, "agent-run:source", occurredAt.AddDays(180));
}
