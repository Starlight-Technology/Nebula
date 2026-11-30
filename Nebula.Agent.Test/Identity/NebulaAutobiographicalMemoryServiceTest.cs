using Nebula.Agent.Application;
using Nebula.Core.Identity;
using Nebula.Services.Identity;

namespace Nebula.Agent.Test.Identity;

public sealed class NebulaAutobiographicalMemoryServiceTest
{
    [Fact]
    public async Task correction_must_invalidate_derived_records_and_create_unconfirmed_replacements()
    {
        var episodes = new InMemoryNebulaEpisodeStore();
        var semanticStore = new InMemoryNebulaSemanticMemoryStore();
        var procedureStore = new InMemoryNebulaProceduralMemoryStore();
        var correctionStore = new InMemoryNebulaEpisodeCorrectionStore();
        var semanticService = new NebulaSemanticMemoryService(semanticStore, episodes);
        var procedureService = new NebulaProceduralMemoryService(procedureStore, episodes);
        var memoryService = new NebulaAutobiographicalMemoryService(
            episodes, semanticStore, procedureStore, correctionStore, semanticService, procedureService);
        var episode = CreateEpisode("user-a", "/workspace/api");
        await episodes.SaveIfAbsentAsync(episode);
        var oldFact = await semanticService.ProposeFromEpisodeAsync("user-a", episode.Id);
        await semanticService.ConfirmAsync("user-a", oldFact!.Id);
        var oldProcedure = await procedureService.ProposeFromEpisodeAsync("user-a", episode.Id);
        await procedureService.ConfirmAsync("user-a", oldProcedure!.Id);

        var corrected = await memoryService.CorrectEpisodeAsync(
            "user-a", episode.Id, "Re-run validation after applying the updated condition", "The corrected run passed successfully.");

        Assert.NotNull(corrected);
        Assert.Equal("operator-correction:" + episode.Provenance, corrected.Provenance);
        Assert.Equal(episode.Evidence, corrected.Evidence);
        var replacementFact = Assert.Single(await semanticStore.GetRecentAsync("user-a"));
        Assert.NotEqual(oldFact.Id, replacementFact.Id);
        Assert.Equal(NebulaSemanticMemoryStatus.Proposed, replacementFact.Status);
        Assert.Null(replacementFact.LastValidatedAt);
        Assert.Empty(await semanticService.SearchConfirmedAsync("user-a", "corrected run passed", episode.Workspace));
        var replacementProcedure = Assert.Single(await procedureStore.GetRecentAsync("user-a"));
        Assert.NotEqual(oldProcedure.Id, replacementProcedure.Id);
        Assert.Equal(NebulaProceduralMemoryStatus.Proposed, replacementProcedure.Status);
    }

    [Fact]
    public async Task forgetting_episode_must_remove_its_derived_memories_without_touching_another_user()
    {
        var episodes = new InMemoryNebulaEpisodeStore();
        var semanticStore = new InMemoryNebulaSemanticMemoryStore();
        var procedureStore = new InMemoryNebulaProceduralMemoryStore();
        var correctionStore = new InMemoryNebulaEpisodeCorrectionStore();
        var semanticService = new NebulaSemanticMemoryService(semanticStore, episodes);
        var procedureService = new NebulaProceduralMemoryService(procedureStore, episodes);
        var memoryService = new NebulaAutobiographicalMemoryService(
            episodes, semanticStore, procedureStore, correctionStore, semanticService, procedureService);
        var target = CreateEpisode("user-a", "/workspace/api");
        var otherUser = CreateEpisode("user-b", "/workspace/api");
        await episodes.SaveIfAbsentAsync(target);
        await episodes.SaveIfAbsentAsync(otherUser);
        await semanticService.ProposeFromEpisodeAsync("user-a", target.Id);
        await procedureService.ProposeFromEpisodeAsync("user-a", target.Id);
        await semanticService.ProposeFromEpisodeAsync("user-b", otherUser.Id);
        await procedureService.ProposeFromEpisodeAsync("user-b", otherUser.Id);

        Assert.True(await memoryService.ForgetEpisodeAsync("user-a", target.Id));

        Assert.Null(await episodes.GetAsync("user-a", target.Id));
        Assert.Empty(await semanticStore.GetRecentAsync("user-a"));
        Assert.Empty(await procedureStore.GetRecentAsync("user-a"));
        Assert.Single(await episodes.GetRecentAsync("user-b"));
        Assert.Single(await semanticStore.GetRecentAsync("user-b"));
        Assert.Single(await procedureStore.GetRecentAsync("user-b"));
        Assert.False(await memoryService.ForgetEpisodeAsync("user-b", target.Id));
    }

    [Fact]
    public async Task forgetting_semantic_and_procedural_items_must_be_user_scoped()
    {
        var episodes = new InMemoryNebulaEpisodeStore();
        var semanticStore = new InMemoryNebulaSemanticMemoryStore();
        var procedureStore = new InMemoryNebulaProceduralMemoryStore();
        var correctionStore = new InMemoryNebulaEpisodeCorrectionStore();
        var semanticService = new NebulaSemanticMemoryService(semanticStore, episodes);
        var procedureService = new NebulaProceduralMemoryService(procedureStore, episodes);
        var memoryService = new NebulaAutobiographicalMemoryService(
            episodes, semanticStore, procedureStore, correctionStore, semanticService, procedureService);
        var episode = CreateEpisode("user-a", "/workspace/api");
        await episodes.SaveIfAbsentAsync(episode);
        var fact = await semanticService.ProposeFromEpisodeAsync("user-a", episode.Id);
        var procedure = await procedureService.ProposeFromEpisodeAsync("user-a", episode.Id);

        Assert.False(await memoryService.ForgetSemanticMemoryAsync("user-b", fact!.Id));
        Assert.False(await memoryService.ForgetProceduralMemoryAsync("user-b", procedure!.Id));
        Assert.True(await memoryService.ForgetSemanticMemoryAsync("user-a", fact.Id));
        Assert.True(await memoryService.ForgetProceduralMemoryAsync("user-a", procedure.Id));
        Assert.Empty(await semanticStore.GetRecentAsync("user-a"));
        Assert.Empty(await procedureStore.GetRecentAsync("user-a"));
        Assert.Single(await episodes.GetRecentAsync("user-a"));
    }

    [Fact]
    public async Task corrections_record_ordered_versions_and_snapshots_and_are_forgotten_with_the_episode()
    {
        var episodes = new InMemoryNebulaEpisodeStore();
        var semanticStore = new InMemoryNebulaSemanticMemoryStore();
        var procedureStore = new InMemoryNebulaProceduralMemoryStore();
        var correctionStore = new InMemoryNebulaEpisodeCorrectionStore();
        var semanticService = new NebulaSemanticMemoryService(semanticStore, episodes);
        var procedureService = new NebulaProceduralMemoryService(procedureStore, episodes);
        var memoryService = new NebulaAutobiographicalMemoryService(
            episodes, semanticStore, procedureStore, correctionStore, semanticService, procedureService);
        var episode = CreateEpisode("user-a", "/workspace/api");
        await episodes.SaveIfAbsentAsync(episode);
        await semanticService.ProposeFromEpisodeAsync("user-a", episode.Id);
        await procedureService.ProposeFromEpisodeAsync("user-a", episode.Id);

        await memoryService.CorrectEpisodeAsync("user-a", episode.Id, "first action", "first outcome");
        await memoryService.CorrectEpisodeAsync("user-a", episode.Id, "second action", "second outcome");

        var history = await memoryService.GetEpisodeHistoryAsync("user-a", episode.Id);
        Assert.Equal(2, history.Count);
        Assert.Equal(2, history[0].Version);
        Assert.Equal(1, history[1].Version);
        Assert.Equal("first action", history[0].PreviousAction);
        Assert.Equal("second action", history[0].CorrectedAction);
        Assert.Equal("second outcome", history[0].CorrectedOutcome);
        Assert.Equal(2, history[0].InvalidatedMemories!.Count);
        Assert.Equal("semantic", history[0].InvalidatedMemories![0].Kind);
        Assert.Equal("procedural", history[0].InvalidatedMemories![1].Kind);
        Assert.Empty(await memoryService.GetEpisodeHistoryAsync("user-b", episode.Id));

        Assert.True(await memoryService.ForgetEpisodeAsync("user-a", episode.Id));
        Assert.Empty(await memoryService.GetEpisodeHistoryAsync("user-a", episode.Id));
    }

    private static NebulaAutobiographicalEpisode CreateEpisode(string user, string workspace)
    {
        var now = DateTimeOffset.UtcNow;
        return new NebulaAutobiographicalEpisode(
            Guid.NewGuid(), user, Guid.NewGuid(), Guid.NewGuid(), now, workspace,
            "Validate API migration", "Run dotnet test for API", "The tests passed",
            "Original task passed successfully.", ["user", "nebula"], ["evidence:verified-run"],
            0.9, "agent-run:original", now.AddDays(180));
    }
}
