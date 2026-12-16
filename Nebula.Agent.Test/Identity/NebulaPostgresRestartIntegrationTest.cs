using Microsoft.EntityFrameworkCore;
using Nebula.Agent.Application;
using Nebula.Core.Identity;
using Nebula.Core.Memory;
using Nebula.Postgres.Context;
using Nebula.Services.Identity;

namespace Nebula.Agent.Test.Identity;

[Collection(nameof(PostgresTestDatabase))]
public sealed class NebulaPostgresRestartIntegrationTest
{
    [PostgresFact]
    public async Task postgres_migrations_state_audit_and_optimistic_concurrency_must_work()
    {
        var connectionString = PostgresTestDatabase.ConnectionString;

        var options = new DbContextOptionsBuilder<PostgresContext>()
            .UseNpgsql(connectionString)
            .Options;
        var identity = new NebulaIdentityManifest(
            NebulaIdentityManifest.CurrentSchemaVersion,
            "Nebula integration",
            "Validate PostgreSQL persistence",
            "A real PostgreSQL integration test.",
            ["Keep auditable state"],
            ["Do not store raw identity in audit"],
            "Direct",
            "pt-BR",
            [],
            [],
            DateTimeOffset.UtcNow);
        var now = DateTimeOffset.UtcNow;
        var presence = new NebulaPresenceState(
            NebulaPresenceStatus.Working,
            "Applying PostgreSQL migrations",
            "integration-test",
            now,
            now,
            "The integration test is exercising the migration and store.");
        var objective = new NebulaObjective(
            Guid.NewGuid(),
            "Restart persistence check",
            NebulaObjectiveOrigin.UserDelegated,
            NebulaObjectiveStatus.Ready,
            "The same objective id is stored once and recovered after context restart.",
            DateTimeOffset.UtcNow);
        var episode = new NebulaAutobiographicalEpisode(
            Guid.NewGuid(),
            "integration-user",
            Guid.NewGuid(),
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            "/tmp/nebula-integration-workspace",
            "Validate episodic memory persistence",
            "Run the PostgreSQL integration test.",
            "The database retained the episode across DbContext instances.",
            "The episode was recovered with its provenance and evidence.",
            ["user", "nebula"],
            ["integration-evidence-1"],
            0.95,
            "integration-test",
            DateTimeOffset.UtcNow.AddDays(30));

        await using (var firstContext = new PostgresContext(options))
        {
            await firstContext.Database.MigrateAsync();
            await firstContext.Database.ExecuteSqlRawAsync(
                "TRUNCATE TABLE nebula_episode_corrections, nebula_procedural_memories, nebula_semantic_memories, nebula_episodes, nebula_objectives, nebula_state_audit; " +
                "UPDATE nebula_state SET \"IdentityJson\" = NULL, \"PresenceJson\" = NULL, " +
                "\"Version\" = gen_random_uuid(), \"UpdatedAt\" = now() WHERE \"StateKey\" = 'default';");
            var scopedRows = await firstContext.NebulaStates.AsNoTracking()
                .Where(row => row.StateKey != "default")
                .OrderBy(row => row.StateKey)
                .Select(row => new { row.StateKey, row.Version })
                .ToListAsync();
            var store = new PostgresNebulaStateStore(firstContext);
            var objectiveStore = new PostgresNebulaObjectiveStore(firstContext, store);
            var episodeStore = new PostgresNebulaEpisodeStore(firstContext);
            var semanticStore = new PostgresNebulaSemanticMemoryStore(firstContext);
            var semanticService = new NebulaSemanticMemoryService(semanticStore, episodeStore);
            var procedureStore = new PostgresNebulaProceduralMemoryStore(firstContext);
            var procedureService = new NebulaProceduralMemoryService(procedureStore, episodeStore);
            await store.SaveIdentityAsync(identity);
            await store.SavePresenceAsync(presence);
            await objectiveStore.CreateIfAbsentAsync(objective);
            await objectiveStore.CreateIfAbsentAsync(objective);
            await episodeStore.SaveIfAbsentAsync(episode);
            await episodeStore.SaveIfAbsentAsync(episode);
            var semanticProposal = await semanticService.ProposeFromEpisodeAsync(episode.UserId, episode.Id);
            Assert.NotNull(semanticProposal);
            Assert.Equal(NebulaSemanticMemoryStatus.Proposed, semanticProposal.Status);
            Assert.Equal(NebulaSemanticMemoryKind.Observed, semanticProposal.Kind);
            Assert.Equal(NebulaMemorySensitivity.Normal, semanticProposal.Sensitivity);
            Assert.Contains(episode.Id, semanticProposal.EffectiveSourceEpisodeIds);
            var procedureProposal = await procedureService.ProposeFromEpisodeAsync(episode.UserId, episode.Id);
            Assert.NotNull(procedureProposal);
            Assert.Equal(NebulaProceduralMemoryStatus.Proposed, procedureProposal.Status);
            Assert.Equal(1, procedureProposal.Version);
            Assert.Equal(episode.Evidence, procedureProposal.Evidence);
            Assert.Empty(await semanticService.SearchConfirmedAsync(
                episode.UserId, "episodic persistence", episode.Workspace));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                episodeStore.SaveIfAbsentAsync(episode with { UserId = "another-user" }));
            Assert.Single(await objectiveStore.GetRecentAsync());
            Assert.Single(await episodeStore.GetRecentAsync(episode.UserId));
            var audit = await store.GetRecentAuditAsync();
            Assert.Equal(3, audit.Count);
            var rows = await firstContext.NebulaStates.AsNoTracking().OrderBy(row => row.StateKey).ToListAsync();
            Assert.Single(rows, row => row.StateKey == "default");
            Assert.Equal(scopedRows, rows.Where(row => row.StateKey != "default")
                .Select(row => new { row.StateKey, row.Version }).ToList());
        }

        await using var staleContext = new PostgresContext(options);
        var staleState = await staleContext.NebulaStates.SingleAsync(row => row.StateKey == "default");

        await using (var restartedContext = new PostgresContext(options))
        {
            var restartedStore = new PostgresNebulaStateStore(restartedContext);
            var restartedObjectiveStore = new PostgresNebulaObjectiveStore(restartedContext, restartedStore);
            var restartedEpisodeStore = new PostgresNebulaEpisodeStore(restartedContext);
            var restartedCorrectionStore = new PostgresNebulaEpisodeCorrectionStore(restartedContext);
            var restartedSemanticStore = new PostgresNebulaSemanticMemoryStore(restartedContext);
            var restartedSemanticService = new NebulaSemanticMemoryService(restartedSemanticStore, restartedEpisodeStore);
            var restartedProcedureStore = new PostgresNebulaProceduralMemoryStore(restartedContext);
            var restartedProcedureService = new NebulaProceduralMemoryService(restartedProcedureStore, restartedEpisodeStore);
            Assert.Equal(identity.Name, (await restartedStore.GetIdentityAsync())?.Name);
            Assert.Equal(presence, await restartedStore.GetPresenceAsync());
            var restoredObjective = await restartedObjectiveStore.GetAsync(objective.Id);
            Assert.NotNull(restoredObjective);
            Assert.Equal(objective.Id, restoredObjective.Id);
            Assert.Equal(objective.Title, restoredObjective.Title);
            Assert.Equal(objective.Origin, restoredObjective.Origin);
            Assert.Equal(objective.Status, restoredObjective.Status);
            Assert.Equal(objective.SuccessCriteria, restoredObjective.SuccessCriteria);
            Assert.Equal(objective.CreatedAt.UtcTicks / 10, restoredObjective.CreatedAt.UtcTicks / 10);
            Assert.Equal(3, (await restartedStore.GetRecentAuditAsync()).Count);
            Assert.Single(await restartedStore.GetRecentAuditAsync(), entry => entry.Kind == NebulaLifeEventKind.ObjectiveCreated);
            var restoredEpisode = await restartedEpisodeStore.GetAsync(episode.UserId, episode.Id);
            Assert.NotNull(restoredEpisode);
            Assert.Equal(episode.Id, restoredEpisode.Id);
            Assert.Equal(episode.UserId, restoredEpisode.UserId);
            Assert.Equal(episode.ConversationId, restoredEpisode.ConversationId);
            Assert.Equal(episode.Workspace, restoredEpisode.Workspace);
            Assert.Equal(episode.Objective, restoredEpisode.Objective);
            Assert.Equal(episode.Action, restoredEpisode.Action);
            Assert.Equal(episode.Observation, restoredEpisode.Observation);
            Assert.Equal(episode.Outcome, restoredEpisode.Outcome);
            Assert.Equal(episode.Participants, restoredEpisode.Participants);
            Assert.Equal(episode.Evidence, restoredEpisode.Evidence);
            Assert.Equal(episode.Provenance, restoredEpisode.Provenance);
            Assert.Equal(episode.OccurredAt.UtcTicks / 10, restoredEpisode.OccurredAt.UtcTicks / 10);
            var recallService = new NebulaEpisodeRecallService(restartedEpisodeStore);
            var recalled = await recallService.SearchAsync(
                episode.UserId,
                "episodic persistence",
                episode.ConversationId,
                episode.Workspace);
            Assert.Single(recalled);
            Assert.Contains(
                episode.Provenance,
                NebulaEpisodeRecallService.BuildPromptContext(recalled));
            var persistedProposal = Assert.Single(await restartedSemanticService.GetProposalsAsync(episode.UserId));
            Assert.Equal(episode.Id, persistedProposal.SourceEpisodeId);
            Assert.Equal(NebulaSemanticMemoryKind.Observed, persistedProposal.Kind);
            Assert.Contains(episode.Id, persistedProposal.EffectiveSourceEpisodeIds);
            Assert.Equal(episode.Provenance, persistedProposal.Provenance);
            Assert.Empty(await restartedSemanticService.SearchConfirmedAsync(
                episode.UserId, "episode provenance evidence", episode.Workspace));
            var confirmedFact = await restartedSemanticService.ConfirmAsync(episode.UserId, persistedProposal.Id);
            Assert.Equal(NebulaSemanticMemoryStatus.Confirmed, confirmedFact?.Status);
            Assert.Single(await restartedSemanticService.SearchConfirmedAsync(
                episode.UserId, "episode provenance evidence", episode.Workspace));
            var procedureReview = Assert.Single(await restartedProcedureService.GetReviewQueueAsync(episode.UserId));
            Assert.Equal(episode.Id, Assert.Single(procedureReview.SourceEpisodeIds));
            Assert.Empty(await restartedProcedureService.SearchConfirmedAsync(
                episode.UserId, "Validate episodic memory persistence", episode.Workspace));
            var confirmedProcedure = await restartedProcedureService.ConfirmAsync(episode.UserId, procedureReview.Id);
            Assert.Equal(NebulaProceduralMemoryStatus.Confirmed, confirmedProcedure?.Status);
            var recalledProcedure = Assert.Single(await restartedProcedureService.SearchConfirmedAsync(
                episode.UserId, "Validate episodic memory persistence", episode.Workspace));
            Assert.Contains("current safety policy", NebulaProceduralMemoryService.BuildPromptContext([recalledProcedure]));
            Assert.Null(await restartedEpisodeStore.GetAsync("different-user", episode.Id));
            Assert.Single(await restartedEpisodeStore.GetRecentAsync(episode.UserId, episode.ConversationId, episode.Workspace));
            var autobiographicalMemoryService = new NebulaAutobiographicalMemoryService(
                restartedEpisodeStore, restartedSemanticStore, restartedProcedureStore, restartedCorrectionStore,
                restartedSemanticService, restartedProcedureService);
            var correctedEpisode = await autobiographicalMemoryService.CorrectEpisodeAsync(
                episode.UserId,
                episode.Id,
                "Run the corrected PostgreSQL integration test.",
                "The corrected PostgreSQL integration test passed successfully.");
            Assert.NotNull(correctedEpisode);
            Assert.StartsWith("operator-correction:", correctedEpisode.Provenance);
            var correctionHistory = Assert.Single(await autobiographicalMemoryService.GetEpisodeHistoryAsync(
                episode.UserId, episode.Id));
            Assert.Equal(1, correctionHistory.Version);
            Assert.Equal(episode.Action, correctionHistory.PreviousAction);
            Assert.Equal(correctedEpisode.Action, correctionHistory.CorrectedAction);
            Assert.Equal(2, correctionHistory.InvalidatedMemories!.Count);
            Assert.Empty(await restartedSemanticService.SearchConfirmedAsync(
                episode.UserId, "episode provenance evidence", episode.Workspace));
            Assert.Equal(NebulaSemanticMemoryStatus.Proposed,
                Assert.Single(await restartedSemanticService.GetProposalsAsync(episode.UserId)).Status);
            Assert.Equal(NebulaProceduralMemoryStatus.Proposed,
                Assert.Single(await restartedProcedureService.GetReviewQueueAsync(episode.UserId)).Status);

            var expiredEpisode = episode with
            {
                Id = Guid.NewGuid(),
                OccurredAt = DateTimeOffset.UtcNow.AddDays(-2),
                ExpiresAt = DateTimeOffset.UtcNow.AddDays(-1)
            };
            await restartedEpisodeStore.SaveIfAbsentAsync(expiredEpisode);
            Assert.Null(await restartedEpisodeStore.GetAsync(episode.UserId, expiredEpisode.Id));
            Assert.Equal(1, await restartedEpisodeStore.DeleteExpiredAsync(DateTimeOffset.UtcNow));
            Assert.Null(await restartedEpisodeStore.GetAsync(episode.UserId, expiredEpisode.Id));
            await restartedStore.SavePresenceAsync(presence with
            {
                Status = NebulaPresenceStatus.Idle,
                CurrentActivity = null,
                ChangedAt = DateTimeOffset.UtcNow,
                LastSeenAt = DateTimeOffset.UtcNow,
                Reason = "The integration run completed."
            });

            var auditOrigin = DateTimeOffset.UtcNow.AddMinutes(-10);
            restartedContext.NebulaStateAudit.AddRange(Enumerable.Range(0, 502).Select(index =>
                new Nebula.Postgres.Context.Entities.NebulaStateAuditEntity
                {
                    Id = Guid.NewGuid(),
                    Kind = (int)NebulaLifeEventKind.PresenceChanged,
                    OccurredAt = auditOrigin.AddTicks(index),
                    Source = "integration-retention-test"
                }));
            await restartedContext.SaveChangesAsync();
            await restartedStore.SavePresenceAsync(presence with
            {
                Status = NebulaPresenceStatus.Idle,
                CurrentActivity = null,
                ChangedAt = DateTimeOffset.UtcNow,
                LastSeenAt = DateTimeOffset.UtcNow,
                Reason = "The audit retention check completed."
            });
            Assert.Equal(500, (await restartedStore.GetRecentAuditAsync(limit: 500)).Count);
        }

        staleState.IdentityJson = "{}";
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => staleContext.SaveChangesAsync());

        await using var operatorContext = new PostgresContext(options);
        var stateStore = new PostgresNebulaStateStore(operatorContext);
        var memoryStore = new PostgresUserMemoryStore(operatorContext);
        var operatorEpisodeStore = new PostgresNebulaEpisodeStore(operatorContext);
        var operatorCorrectionStore = new PostgresNebulaEpisodeCorrectionStore(operatorContext);
        var operatorSemanticStore = new PostgresNebulaSemanticMemoryStore(operatorContext);
        var operatorProcedureStore = new PostgresNebulaProceduralMemoryStore(operatorContext);
        var operatorData = new NebulaOperatorDataService(
            new NebulaIdentityService(stateStore), memoryStore, operatorEpisodeStore, operatorSemanticStore,
            operatorProcedureStore, operatorCorrectionStore);
        await memoryStore.SaveAsync(new UserMemoryEntry(
            Guid.NewGuid(),
            "integration-user",
            UserMemoryKind.Language,
            "Language",
            "pt-BR",
            DateTimeOffset.UtcNow));
        var backup = await operatorData.ExportJsonAsync("integration-user");
        await memoryStore.SaveAsync(new UserMemoryEntry(
            Guid.NewGuid(),
            "integration-user",
            UserMemoryKind.Language,
            "Language",
            "en-US",
            DateTimeOffset.UtcNow));

        await operatorData.ImportJsonAsync("integration-user", backup);

        Assert.Equal("pt-BR", Assert.Single(await memoryStore.GetRecentAsync("integration-user")).Value);
        await operatorData.DeleteOperatorDataAsync("integration-user");
        Assert.Null(await stateStore.GetIdentityAsync());
        Assert.Null(await stateStore.GetPresenceAsync());
        Assert.Empty(await memoryStore.GetRecentAsync("integration-user"));
        Assert.Empty(await operatorEpisodeStore.GetRecentAsync("integration-user"));
        Assert.Empty(await operatorSemanticStore.GetRecentAsync("integration-user"));
        Assert.Empty(await operatorProcedureStore.GetRecentAsync("integration-user"));
        Assert.Contains(
            await stateStore.GetRecentAuditAsync(),
            entry => entry.Kind == NebulaLifeEventKind.OperatorDataErased);
    }
}
