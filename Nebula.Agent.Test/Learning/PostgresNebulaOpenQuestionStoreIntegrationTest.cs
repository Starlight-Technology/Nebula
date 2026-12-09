using Microsoft.EntityFrameworkCore;

using Nebula.Core.Learning;
using Nebula.Postgres.Context;
using Nebula.Services.Learning;

namespace Nebula.Agent.Test.Learning;

public sealed class PostgresNebulaOpenQuestionStoreIntegrationTest
{
    [Fact]
    public async Task postgres_open_questions_migrate_deduplicate_update_and_delete()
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
        var userId = $"open-question-integration-{Guid.NewGuid():N}";
        await using var context = new PostgresContext(options);
        await context.Database.MigrateAsync();
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM nebula_open_questions WHERE \"UserId\" = {userId}");

        var store = new PostgresNebulaOpenQuestionStore(context);
        var service = new NebulaOpenQuestionService(store);
        var created = await service.CreateAsync(
            userId,
            "/integration",
            "Como validar a migration de perguntas?",
            "Garantir persistencia real no PostgreSQL.",
            "A pergunta e recuperada apos novo contexto.",
            priority: 65,
            estimatedCost: 3,
            origin: NebulaOpenQuestionOrigin.SystemSuggestion);
        var duplicate = await service.CreateAsync(
            userId,
            "/integration",
            "  Como validar a migration de perguntas?  ",
            "Tentativa duplicada.",
            "Nao criar segunda linha.");

        Assert.Equal(created.Id, duplicate.Id);
        Assert.False(created.ResearchAuthorized);

        var authorized = await service.AuthorizeResearchAsync(
            userId,
            created.Id,
            "operator");
        Assert.True(authorized.ResearchAuthorized);

        await using (var secondContext = new PostgresContext(options))
        {
            var secondStore = new PostgresNebulaOpenQuestionStore(secondContext);
            var secondService = new NebulaOpenQuestionService(secondStore);
            var recovered = await secondService.GetAsync(userId, created.Id);
            Assert.NotNull(recovered);
            Assert.Equal(NebulaOpenQuestionStatus.Open, recovered!.Status);
            Assert.True(recovered.ResearchAuthorized);
            Assert.Equal(65, recovered.Priority);
            Assert.Equal(3, recovered.EstimatedCost);

            var answered = await secondService.ChangeStatusAsync(
                userId,
                created.Id,
                NebulaOpenQuestionStatus.Answered,
                "A migration e o store foram validados via PostgreSQL real.");
            Assert.Equal(NebulaOpenQuestionStatus.Answered, answered.Status);
            Assert.NotNull(answered.ClosedAt);
            Assert.True(await secondStore.DeleteAsync(userId, created.Id));
        }

        Assert.Empty(await store.GetRecentAsync(userId));
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM nebula_open_questions WHERE \"UserId\" = {userId}");
    }
}
