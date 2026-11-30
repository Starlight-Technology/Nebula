using Nebula.Agent.Application;
using Nebula.Core.Identity;
using Nebula.Core.Memory;
using Nebula.Services.Identity;
using Nebula.Services.Memory;

namespace Nebula.Agent.Test.Identity;

public sealed class NebulaOperatorDataServiceTest
{
    [Fact]
    public async Task export_import_must_round_trip_identity_and_reassign_user_preferences()
    {
        var stateStore = new InMemoryNebulaStateStore();
        var memoryStore = new InMemoryUserMemoryStore();
        var episodeStore = new InMemoryNebulaEpisodeStore();
        var semanticStore = new InMemoryNebulaSemanticMemoryStore();
        var procedureStore = new InMemoryNebulaProceduralMemoryStore();
        var correctionStore = new InMemoryNebulaEpisodeCorrectionStore();
        var identityService = new NebulaIdentityService(stateStore);
        var operatorData = new NebulaOperatorDataService(
            identityService, memoryStore, episodeStore, semanticStore, procedureStore, correctionStore);
        var semanticService = new NebulaSemanticMemoryService(semanticStore, episodeStore);
        var procedureService = new NebulaProceduralMemoryService(procedureStore, episodeStore);
        var memoryService = new NebulaAutobiographicalMemoryService(
            episodeStore, semanticStore, procedureStore, correctionStore, semanticService, procedureService);
        await identityService.SaveIdentityAsync(CreateManifest());
        await identityService.SavePresenceAsync(CreatePresence());
        await memoryStore.SaveAsync(CreatePreference("source-user", "formal"));
        var sourceEpisode = CreateEpisode("source-user");
        await episodeStore.SaveIfAbsentAsync(sourceEpisode);
        var semanticProposal = await semanticService.ProposeFromEpisodeAsync("source-user", sourceEpisode.Id);
        await semanticService.ConfirmAsync("source-user", semanticProposal!.Id);
        var procedureProposal = await procedureService.ProposeFromEpisodeAsync("source-user", sourceEpisode.Id);
        Assert.NotNull(procedureProposal);
        await procedureService.ConfirmAsync("source-user", procedureProposal.Id);
        await memoryService.CorrectEpisodeAsync(
            "source-user",
            sourceEpisode.Id,
            "Run the corrected PostgreSQL validation",
            "The corrected PostgreSQL validation passed.");
        var json = await operatorData.ExportJsonAsync("source-user");

        await memoryStore.SaveAsync(CreatePreference("target-user", "old"));
        await operatorData.ImportJsonAsync("target-user", json);

        Assert.Equal("Nebula", (await identityService.GetIdentityAsync())?.Name);
        Assert.Single(await memoryStore.GetRecentAsync("target-user"), entry => entry.Value == "formal");
        Assert.Single(await memoryStore.GetRecentAsync("source-user"), entry => entry.Value == "formal");
        var importedEpisode = Assert.Single(await episodeStore.GetRecentAsync("target-user"));
        Assert.NotEqual(sourceEpisode.Id, importedEpisode.Id);
        Assert.Equal("target-user", importedEpisode.UserId);
        var importedFact = Assert.Single(await semanticStore.GetRecentAsync("target-user"));
        Assert.Equal(importedEpisode.Id, importedFact.SourceEpisodeId);
        Assert.Equal(NebulaSemanticMemoryStatus.Proposed, importedFact.Status);
        Assert.Equal(semanticProposal!.Kind, importedFact.Kind);
        Assert.Equal(semanticProposal!.Sensitivity, importedFact.Sensitivity);
        Assert.Contains(importedEpisode.Id, importedFact.EffectiveSourceEpisodeIds);
        Assert.Empty(await semanticService.SearchConfirmedAsync(
            "target-user", "PostgreSQL validation", importedEpisode.Workspace));
        var importedProcedure = Assert.Single(await procedureStore.GetRecentAsync("target-user"));
        Assert.Equal("target-user", importedProcedure.UserId);
        Assert.Equal(importedEpisode.Id, Assert.Single(importedProcedure.SourceEpisodeIds));
        Assert.Equal(NebulaProceduralMemoryStatus.Proposed, importedProcedure.Status);
        Assert.Empty(await procedureService.SearchConfirmedAsync(
            "target-user", "PostgreSQL persistence", importedEpisode.Workspace));
        var importedCorrection = Assert.Single(await correctionStore.GetForEpisodeAsync("target-user", importedEpisode.Id));
        Assert.Equal("target-user", importedCorrection.UserId);
        Assert.Equal(1, importedCorrection.Version);
        Assert.Equal(2, importedCorrection.InvalidatedMemories!.Count);
        Assert.Equal("Run integration validation", importedCorrection.PreviousAction);
        Assert.Equal("Run the corrected PostgreSQL validation", importedCorrection.CorrectedAction);
    }

    [Fact]
    public async Task import_must_validate_all_records_before_mutating_stores()
    {
        var stateStore = new InMemoryNebulaStateStore();
        var memoryStore = new InMemoryUserMemoryStore();
        var identityService = new NebulaIdentityService(stateStore);
        var operatorData = new NebulaOperatorDataService(identityService, memoryStore);
        await memoryStore.SaveAsync(CreatePreference("target-user", "keep-me"));
        var invalid = new NebulaOperatorDataExport(
            NebulaOperatorDataService.CurrentExportVersion,
            DateTimeOffset.UtcNow,
            CreateManifest(),
            CreatePresence() with { Status = (NebulaPresenceStatus)999 },
            []);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            operatorData.ImportJsonAsync("target-user", System.Text.Json.JsonSerializer.Serialize(invalid)));

        Assert.Null(await identityService.GetIdentityAsync());
        Assert.Equal("keep-me", Assert.Single(await memoryStore.GetRecentAsync("target-user")).Value);
    }

    [Fact]
    public async Task delete_operator_data_must_erase_identity_presence_and_user_preferences()
    {
        var stateStore = new InMemoryNebulaStateStore();
        var memoryStore = new InMemoryUserMemoryStore();
        var episodeStore = new InMemoryNebulaEpisodeStore();
        var semanticStore = new InMemoryNebulaSemanticMemoryStore();
        var procedureStore = new InMemoryNebulaProceduralMemoryStore();
        var correctionStore = new InMemoryNebulaEpisodeCorrectionStore();
        var identityService = new NebulaIdentityService(stateStore);
        var operatorData = new NebulaOperatorDataService(
            identityService, memoryStore, episodeStore, semanticStore, procedureStore, correctionStore);
        await identityService.SaveIdentityAsync(CreateManifest());
        await identityService.SavePresenceAsync(CreatePresence());
        await memoryStore.SaveAsync(CreatePreference("target-user", "formal"));
        var episode = CreateEpisode("target-user");
        await episodeStore.SaveIfAbsentAsync(episode);
        var semanticService = new NebulaSemanticMemoryService(semanticStore, episodeStore);
        var procedureService = new NebulaProceduralMemoryService(procedureStore, episodeStore);
        await semanticService.ProposeFromEpisodeAsync("target-user", episode.Id);
        await procedureService.ProposeFromEpisodeAsync("target-user", episode.Id);
        await new NebulaAutobiographicalMemoryService(
                episodeStore, semanticStore, procedureStore, correctionStore, semanticService, procedureService)
            .CorrectEpisodeAsync("target-user", episode.Id, "Corrected action", "Corrected outcome");
        Assert.Single(await correctionStore.GetForEpisodeAsync("target-user", episode.Id));

        await operatorData.DeleteOperatorDataAsync("target-user");

        Assert.Null(await identityService.GetIdentityAsync());
        Assert.Null(await identityService.GetPresenceAsync());
        Assert.Empty(await memoryStore.GetRecentAsync("target-user"));
        Assert.Empty(await episodeStore.GetRecentAsync("target-user"));
        Assert.Empty(await semanticStore.GetRecentAsync("target-user"));
        Assert.Empty(await procedureStore.GetRecentAsync("target-user"));
        Assert.Empty(await correctionStore.GetForUserAsync("target-user"));
        Assert.Contains(
            await identityService.GetRecentAuditAsync(),
            entry => entry.Kind == NebulaLifeEventKind.OperatorDataErased);
    }

    private static UserMemoryEntry CreatePreference(string userId, string value) => new(
        Guid.NewGuid(),
        userId,
        UserMemoryKind.Style,
        "Style",
        value,
        DateTimeOffset.UtcNow);

    private static NebulaAutobiographicalEpisode CreateEpisode(string userId)
    {
        var now = DateTimeOffset.UtcNow;
        return new NebulaAutobiographicalEpisode(
            Guid.NewGuid(), userId, Guid.NewGuid(), Guid.NewGuid(), now, "/workspace/project",
            "Validate PostgreSQL persistence", "Run integration validation", "The operation completed",
            "PostgreSQL validation passed for this project.", ["user", "nebula"], ["evidence:1"],
            0.9, "agent-run:verified", now.AddDays(180));
    }

    private static NebulaIdentityManifest CreateManifest() => new(
        NebulaIdentityManifest.CurrentSchemaVersion,
        "Nebula",
        "Local-first assistant",
        "Operational identity",
        ["Transparency"],
        ["No inferred permissions"],
        "Clear",
        "pt-BR",
        [],
        [new AuthorizedRelationship("operator", "Authorized operator", true)],
        DateTimeOffset.UtcNow);

    private static NebulaPresenceState CreatePresence()
    {
        var now = DateTimeOffset.UtcNow;
        return new NebulaPresenceState(
            NebulaPresenceStatus.Idle,
            null,
            null,
            now,
            now,
            "No active tasks.");
    }
}
