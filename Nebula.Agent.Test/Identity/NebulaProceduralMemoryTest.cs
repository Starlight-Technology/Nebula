using Nebula.Agent.Application;
using Nebula.Core.Identity;
using Nebula.Services.Identity;

namespace Nebula.Agent.Test.Identity;

public sealed class NebulaProceduralMemoryTest
{
    [Fact]
    public async Task completed_episode_creates_deduplicated_review_only_playbook_with_sources_risks_and_version()
    {
        var episodes = new InMemoryNebulaEpisodeStore();
        var store = new InMemoryNebulaProceduralMemoryStore();
        var service = new NebulaProceduralMemoryService(store, episodes);
        var episode = CreateEpisode("user-a", "/workspace/api", "Repair PostgreSQL migration tests");
        var duplicate = CreateEpisode("user-a", "/workspace/api", "Repair PostgreSQL migration tests");
        await episodes.SaveIfAbsentAsync(episode);
        await episodes.SaveIfAbsentAsync(duplicate);

        var proposal = await service.ProposeFromEpisodeAsync("user-a", episode.Id);
        var deduplicated = await service.ProposeFromEpisodeAsync("user-a", duplicate.Id);

        Assert.NotNull(proposal);
        Assert.Equal(proposal.Id, deduplicated?.Id);
        Assert.Equal(NebulaProceduralMemoryStatus.Proposed, proposal.Status);
        Assert.Equal(1, proposal.Version);
        Assert.Equal(NebulaProcedureRisk.Unassessed, proposal.Risk);
        Assert.Equal(episode.Id, Assert.Single(proposal.SourceEpisodeIds));
        Assert.Equal(episode.Evidence, proposal.Evidence);
        Assert.NotEmpty(proposal.Preconditions);
        Assert.NotEmpty(proposal.Steps);
        Assert.NotEmpty(proposal.RiskNotes);
        Assert.Empty(await service.SearchConfirmedAsync("user-a", "PostgreSQL migration", episode.Workspace));

        await service.ConfirmAsync("user-a", proposal.Id);
        var recalled = Assert.Single(await service.SearchConfirmedAsync(
            "user-a", "Repair PostgreSQL migration tests", episode.Workspace));
        var context = NebulaProceduralMemoryService.BuildPromptContext([recalled]);
        Assert.Contains("guidance only", context);
        Assert.Contains("current safety policy", context);
        Assert.Contains("Evidence:", context);
        Assert.Empty(await service.SearchConfirmedAsync("user-b", "PostgreSQL migration", episode.Workspace));
        Assert.Empty(await service.SearchConfirmedAsync("user-a", "PostgreSQL migration", "/workspace/other"));
    }

    [Fact]
    public async Task procedures_older_than_validation_window_must_leave_recall_and_return_to_review()
    {
        var episodes = new InMemoryNebulaEpisodeStore();
        var store = new InMemoryNebulaProceduralMemoryStore();
        var service = new NebulaProceduralMemoryService(store, episodes);
        var episode = CreateEpisode("user-a", "/workspace/api", "Build the API");
        await episodes.SaveIfAbsentAsync(episode);
        var proposal = await service.ProposeFromEpisodeAsync("user-a", episode.Id);
        await store.SetStatusAsync("user-a", proposal!.Id, NebulaProceduralMemoryStatus.Confirmed,
            DateTimeOffset.UtcNow.AddDays(-91));

        Assert.Empty(await service.SearchConfirmedAsync("user-a", "Build API", episode.Workspace));
        Assert.Equal(NebulaProceduralMemoryStatus.NeedsRevalidation,
            Assert.Single(await service.GetReviewQueueAsync("user-a")).Status);
    }

    private static NebulaAutobiographicalEpisode CreateEpisode(string user, string workspace, string objective)
    {
        var now = DateTimeOffset.UtcNow;
        return new NebulaAutobiographicalEpisode(
            Guid.NewGuid(), user, Guid.NewGuid(), Guid.NewGuid(), now, workspace,
            objective, "Build: dotnet test Nebula.Api.Tests", "All assertions passed",
            "Completed successfully", ["user", "nebula"], ["evidence:run-step-1", "hash:abc"],
            0.94, "agent-run:verified", now.AddDays(180));
    }
}
