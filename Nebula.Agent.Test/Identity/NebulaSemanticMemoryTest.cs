using Nebula.Agent.Application;
using Nebula.Core.Identity;
using Nebula.Services.Identity;

namespace Nebula.Agent.Test.Identity;

public sealed class NebulaSemanticMemoryTest
{
    [Fact]
    public async Task episode_outcome_must_remain_a_proposal_until_operator_confirmation()
    {
        var episodeStore = new InMemoryNebulaEpisodeStore();
        var semanticStore = new InMemoryNebulaSemanticMemoryStore();
        var service = new NebulaSemanticMemoryService(semanticStore, episodeStore);
        var episode = CreateEpisode("user-a", "/workspace/api", "PostgreSQL migrations pass after restart.");
        await episodeStore.SaveIfAbsentAsync(episode);

        var proposal = await service.ProposeFromEpisodeAsync("user-a", episode.Id);

        Assert.NotNull(proposal);
        Assert.Equal(NebulaSemanticMemoryStatus.Proposed, proposal.Status);
        Assert.Null(proposal.LastValidatedAt);
        Assert.Equal(episode.Id, proposal.SourceEpisodeId);
        Assert.Equal(episode.Provenance, proposal.Provenance);
        Assert.Single(await service.GetProposalsAsync("user-a"));
        Assert.Empty(await service.SearchConfirmedAsync(
            "user-a", "PostgreSQL migrations", episode.Workspace));

        var confirmed = await service.ConfirmAsync("user-a", proposal.Id);
        Assert.Equal(NebulaSemanticMemoryStatus.Confirmed, confirmed?.Status);
        Assert.NotNull(confirmed?.LastValidatedAt);
        var recalls = await service.SearchConfirmedAsync(
            "user-a", "PostgreSQL migrations", episode.Workspace);
        var recall = Assert.Single(recalls);
        Assert.Equal(proposal.Id, recall.Fact.Id);
        Assert.Contains("PostgreSQL", NebulaSemanticMemoryService.BuildPromptContext(recalls));
        Assert.Empty(await service.SearchConfirmedAsync(
            "user-b", "PostgreSQL migrations", episode.Workspace));
    }

    [Fact]
    public async Task semantic_proposals_must_deduplicate_by_workspace_and_expire_from_recall_after_validation_age()
    {
        var episodeStore = new InMemoryNebulaEpisodeStore();
        var semanticStore = new InMemoryNebulaSemanticMemoryStore();
        var service = new NebulaSemanticMemoryService(semanticStore, episodeStore);
        var first = CreateEpisode("user-a", "/workspace/api", "Build passed for the service.");
        var second = CreateEpisode("user-a", "/workspace/api", "Build passed for the service.");
        await episodeStore.SaveIfAbsentAsync(first);
        await episodeStore.SaveIfAbsentAsync(second);

        var proposal1 = await service.ProposeFromEpisodeAsync("user-a", first.Id);
        var proposal2 = await service.ProposeFromEpisodeAsync("user-a", second.Id);

        Assert.Equal(proposal1?.Id, proposal2?.Id);
        Assert.Single(await service.GetProposalsAsync("user-a"));
        await semanticStore.SetStatusAsync(
            "user-a", proposal1!.Id, NebulaSemanticMemoryStatus.Confirmed, DateTimeOffset.UtcNow.AddDays(-91));
        Assert.Empty(await service.SearchConfirmedAsync("user-a", "build service", first.Workspace));
    }

    [Fact]
    public async Task synthesized_proposals_link_all_similar_episodes_and_require_confirmation()
    {
        var episodeStore = new InMemoryNebulaEpisodeStore();
        var semanticStore = new InMemoryNebulaSemanticMemoryStore();
        var service = new NebulaSemanticMemoryService(semanticStore, episodeStore);
        var first = CreateEpisode("user-a", "/workspace/api", "PostgreSQL migration tests passed successfully.");
        var second = CreateEpisode("user-a", "/workspace/api", "PostgreSQL migration tests passed successfully.");
        await episodeStore.SaveIfAbsentAsync(first);
        await episodeStore.SaveIfAbsentAsync(second);

        var proposals = await service.ProposeSynthesizedAsync("user-a", "/workspace/api");
        var synthesized = Assert.Single(proposals);
        Assert.Equal(NebulaSemanticMemoryKind.Synthesized, synthesized.Kind);
        Assert.Equal(NebulaSemanticMemoryStatus.Proposed, synthesized.Status);
        Assert.Equal(2, synthesized.EffectiveSourceEpisodeIds.Count);
        Assert.Contains(first.Id, synthesized.EffectiveSourceEpisodeIds);
        Assert.Contains(second.Id, synthesized.EffectiveSourceEpisodeIds);
        Assert.Empty(await service.SearchConfirmedAsync("user-a", "PostgreSQL migration", "/workspace/api"));

        var duplicate = await service.ProposeSynthesizedAsync("user-a", "/workspace/api");
        Assert.Equal(synthesized.Id, Assert.Single(duplicate).Id);

        var confirmed = await service.ConfirmAsync("user-a", synthesized.Id);
        Assert.Equal(NebulaSemanticMemoryStatus.Confirmed, confirmed?.Status);
        var recall = Assert.Single(await service.SearchConfirmedAsync("user-a", "PostgreSQL migration", "/workspace/api"));
        Assert.Equal(NebulaSemanticMemoryKind.Synthesized, recall.Fact.Kind);
        Assert.Contains("Synthesized", NebulaSemanticMemoryService.BuildPromptContext([recall]));
    }

    [Fact]
    public async Task conflicting_source_episodes_block_confirmation_until_the_conflict_is_resolved()
    {
        var episodeStore = new InMemoryNebulaEpisodeStore();
        var semanticStore = new InMemoryNebulaSemanticMemoryStore();
        var service = new NebulaSemanticMemoryService(semanticStore, episodeStore);
        var passing = CreateEpisode("user-a", "/workspace/api", "PostgreSQL migration tests passed successfully.");
        var failing = CreateEpisode("user-a", "/workspace/api", "PostgreSQL migration tests failed with an error.");
        await episodeStore.SaveIfAbsentAsync(passing);
        await episodeStore.SaveIfAbsentAsync(failing);
        var proposal = await service.ProposeFromEpisodeAsync("user-a", passing.Id);

        var blocked = await service.ConfirmAsync("user-a", proposal!.Id);

        Assert.Equal(NebulaSemanticMemoryStatus.Conflicted, blocked?.Status);
        Assert.Null(blocked?.LastValidatedAt);
        Assert.Empty(await service.SearchConfirmedAsync("user-a", "PostgreSQL migration", "/workspace/api"));
        Assert.Contains(await service.GetProposalsAsync("user-a"),
            fact => fact.Id == proposal.Id && fact.Status == NebulaSemanticMemoryStatus.Conflicted);

        var stillConflicted = await service.ResolveConflictedAsync("user-a", proposal.Id, confirm: true);
        Assert.Equal(NebulaSemanticMemoryStatus.Conflicted, stillConflicted?.Status);

        await episodeStore.DeleteAsync("user-a", failing.Id);
        var resolved = await service.ResolveConflictedAsync("user-a", proposal.Id, confirm: true);
        Assert.Equal(NebulaSemanticMemoryStatus.Confirmed, resolved?.Status);
    }

    [Fact]
    public async Task sensitive_memories_stay_reviewable_but_are_never_recalled()
    {
        var episodeStore = new InMemoryNebulaEpisodeStore();
        var semanticStore = new InMemoryNebulaSemanticMemoryStore();
        var service = new NebulaSemanticMemoryService(semanticStore, episodeStore);
        var episode = CreateEpisode("user-a", "/workspace/api",
            "Deployed with password=hunter2 and notified ops@example.com.");
        await episodeStore.SaveIfAbsentAsync(episode);
        var proposal = await service.ProposeFromEpisodeAsync("user-a", episode.Id);

        Assert.Equal(NebulaMemorySensitivity.Sensitive, proposal!.Sensitivity);
        var confirmed = await service.ConfirmAsync("user-a", proposal.Id);
        Assert.Equal(NebulaSemanticMemoryStatus.Confirmed, confirmed?.Status);
        Assert.Empty(await service.SearchConfirmedAsync("user-a", "deployed password", "/workspace/api"));
        Assert.Equal(string.Empty, NebulaSemanticMemoryService.BuildPromptContext(
            [new NebulaSemanticRecall(confirmed!, 0.9, "test")]));
    }

    private static NebulaAutobiographicalEpisode CreateEpisode(string user, string workspace, string outcome)
    {
        var now = DateTimeOffset.UtcNow;
        return new NebulaAutobiographicalEpisode(
            Guid.NewGuid(), user, Guid.NewGuid(), Guid.NewGuid(), now, workspace,
            "Run integration tests", "Ran dotnet test", "All tests passed", outcome,
            ["user", "nebula"], ["evidence:test"], 0.92, "agent-run:verified", now.AddDays(180));
    }
}
