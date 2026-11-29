using Nebula.Agent.Application;
using Nebula.Core.Identity;
using Nebula.Services.Identity;

namespace Nebula.Agent.Test.Identity;

public sealed class NebulaEpisodeConsolidationTest
{
    [Fact]
    public async Task analyzer_must_group_similar_episodes_and_flag_opposite_outcomes_without_mutating_memory()
    {
        var store = new InMemoryNebulaEpisodeStore();
        var service = new NebulaEpisodeConsolidationService(store);
        var first = CreateEpisode("user-a", "/workspace/api", "Run PostgreSQL migration tests", "PostgreSQL migration tests passed successfully.");
        var duplicate = CreateEpisode("user-a", "/workspace/api", "Run PostgreSQL migration tests", "PostgreSQL migration tests passed successfully.");
        var conflict = CreateEpisode("user-a", "/workspace/api", "Run PostgreSQL migration tests", "PostgreSQL migration tests failed with an error.");
        await store.SaveIfAbsentAsync(first);
        await store.SaveIfAbsentAsync(duplicate);
        await store.SaveIfAbsentAsync(conflict);
        await store.SaveIfAbsentAsync(CreateEpisode("user-b", "/workspace/api", first.Objective, first.Outcome));
        await store.SaveIfAbsentAsync(CreateEpisode("user-a", "/workspace/other", first.Objective, first.Outcome));

        var report = await service.AnalyzeAsync("user-a", "/workspace/api");

        Assert.Equal(3, report.EpisodesAnalyzed);
        Assert.Single(report.SimilarGroups);
        Assert.Equal(2, report.SimilarGroups[0].Episodes.Count);
        var detectedConflict = Assert.Single(report.PotentialConflicts);
        Assert.Equal(first.Objective, detectedConflict.First.Objective);
        Assert.Contains(conflict.Outcome, new[] { detectedConflict.First.Outcome, detectedConflict.Second.Outcome });
        Assert.Contains(first.Outcome, new[] { detectedConflict.First.Outcome, detectedConflict.Second.Outcome });
        Assert.Equal(3, (await store.GetRecentAsync("user-a", workspace: "/workspace/api")).Count);
    }

    [Fact]
    public async Task analyzer_must_not_return_other_user_or_workspace_episodes()
    {
        var store = new InMemoryNebulaEpisodeStore();
        var service = new NebulaEpisodeConsolidationService(store);
        var episode = CreateEpisode("user-b", "/workspace/secret", "Build project", "Build passed");
        await store.SaveIfAbsentAsync(episode);

        Assert.Equal(0, (await service.AnalyzeAsync("user-a", "/workspace/secret")).EpisodesAnalyzed);
        Assert.Equal(0, (await service.AnalyzeAsync("user-b", "/workspace/public")).EpisodesAnalyzed);
    }

    [Fact]
    public async Task single_episode_analysis_flags_only_conflicts_involving_that_episode()
    {
        var store = new InMemoryNebulaEpisodeStore();
        var service = new NebulaEpisodeConsolidationService(store);
        var passing = CreateEpisode("user-a", "/workspace/api", "Run PostgreSQL migration tests", "PostgreSQL migration tests passed successfully.");
        var failing = CreateEpisode("user-a", "/workspace/api", "Run PostgreSQL migration tests", "PostgreSQL migration tests failed with an error.");
        await store.SaveIfAbsentAsync(passing);
        await store.SaveIfAbsentAsync(failing);
        await store.SaveIfAbsentAsync(CreateEpisode("user-a", "/workspace/other", "Run PostgreSQL migration tests", "PostgreSQL migration tests failed with an error."));

        var report = await service.AnalyzeEpisodeAsync("user-a", passing.Id);

        var conflict = Assert.Single(report.PotentialConflicts);
        Assert.True(conflict.First.Id == passing.Id || conflict.Second.Id == passing.Id);
        var conflictingIds = await service.GetConflictingEpisodeIdsAsync("user-a", "/workspace/api");
        Assert.Contains(passing.Id, conflictingIds);
        Assert.Contains(failing.Id, conflictingIds);
        Assert.Empty(await service.GetConflictingEpisodeIdsAsync("user-b", "/workspace/api"));
    }

    private static NebulaAutobiographicalEpisode CreateEpisode(
        string user,
        string workspace,
        string objective,
        string outcome)
    {
        var now = DateTimeOffset.UtcNow;
        return new NebulaAutobiographicalEpisode(
            Guid.NewGuid(), user, Guid.NewGuid(), Guid.NewGuid(), now, workspace,
            objective, "Run terminal test command", "Observed exit code and output", outcome,
            ["user", "nebula"], ["evidence:test-run"], 0.9, "agent-run:test", now.AddDays(180));
    }
}
