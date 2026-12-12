using Microsoft.EntityFrameworkCore;

using Nebula.Core.Learning;
using Nebula.Postgres.Context;

namespace Nebula.Agent.Test.Learning;

public sealed class NebulaPhase18PostgresIntegrationTest
{
    [Fact]
    public async Task postgres_phase18_migration_and_feedback_store_roundtrip()
    {
        var connectionString = Environment.GetEnvironmentVariable(
            "NEBULA_TEST_POSTGRES_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        var options = new DbContextOptionsBuilder<PostgresContext>()
            .UseNpgsql(connectionString)
            .Options;
        var userId = $"phase18-integration-{Guid.NewGuid():N}";
        await using var context = new PostgresContext(options);
        await context.Database.MigrateAsync();
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM nebula_feedback WHERE \"UserId\" = {userId}");
        await context.Database.ExecuteSqlRawAsync(
            "SELECT \"ClaimKind\" FROM knowledge_facts LIMIT 0");
        await context.Database.ExecuteSqlRawAsync(
            "SELECT \"Hypothesis\", \"Variables\", \"Environment\", \"Procedure\", " +
            "\"Result\", \"Reproducibility\", \"Conclusion\", \"Isolated\" " +
            "FROM knowledge_experiments LIMIT 0");

        var store = new PostgresNebulaFeedbackStore(context);
        var entry = new NebulaFeedbackEntry(
            Guid.NewGuid(),
            userId,
            NebulaFeedbackTargetKind.KnowledgeItem,
            Guid.NewGuid(),
            NebulaFeedbackAction.Correct,
            "Correcao do operador.",
            "Texto corrigido.",
            DateTimeOffset.UtcNow,
            "registrado para revisao do conhecimento");
        await store.AddAsync(entry);

        await using (var secondContext = new PostgresContext(options))
        {
            var secondStore = new PostgresNebulaFeedbackStore(secondContext);
            var recovered = await secondStore.GetRecentAsync(userId);
            Assert.Single(recovered);
            Assert.Equal(entry.Id, recovered[0].Id);
            Assert.Equal(NebulaFeedbackAction.Correct, recovered[0].Action);
            Assert.Equal("Texto corrigido.", recovered[0].Correction);
            Assert.Equal(1, await secondStore.DeleteAllAsync(userId));
        }

        Assert.Empty(await store.GetRecentAsync(userId));
    }
}
