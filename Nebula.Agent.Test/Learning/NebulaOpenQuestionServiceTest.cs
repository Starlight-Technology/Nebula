using Nebula.Core.Autonomy;
using Nebula.Core.Identity;
using Nebula.Core.Learning;
using Nebula.Services.Identity;
using Nebula.Services.Learning;

namespace Nebula.Agent.Test.Learning;

public sealed class NebulaOpenQuestionServiceTest
{
    [Fact]
    public async Task operator_question_is_authorized_and_deduplicated()
    {
        var store = new InMemoryNebulaOpenQuestionStore();
        var service = CreateService(store);

        var first = await service.CreateAsync(
            "operator",
            "/workspace",
            "Como o cache de documentacao e invalidado?",
            "Evitar conhecimento obsoleto.",
            "Responder com a regra e a fonte.",
            priority: 70,
            estimatedCost: 2,
            authorizedBy: "operator");
        var second = await service.CreateAsync(
            "operator",
            "/workspace",
            "  Como o cache de documentacao e invalidado?  ",
            "Motivacao duplicada.",
            "Criterio duplicado.");

        Assert.Equal(first.Id, second.Id);
        Assert.True(first.ResearchAuthorized);
        Assert.Equal(NebulaOpenQuestionOrigin.Operator, first.Origin);
        Assert.Equal(70, first.Priority);
        Assert.Equal(2, first.EstimatedCost);
        Assert.Single(await store.GetRecentAsync("operator", "/workspace"));
    }

    [Fact]
    public async Task system_suggestion_requires_explicit_authorization()
    {
        var store = new InMemoryNebulaOpenQuestionStore();
        var service = CreateService(store);

        var question = await service.CreateAsync(
            "operator",
            "/workspace",
            "Quais dependencias mudaram?",
            "Sugestao do worker.",
            "Listar dependencias e changelog.",
            origin: NebulaOpenQuestionOrigin.SystemSuggestion);

        Assert.False(question.ResearchAuthorized);
        Assert.Null(question.AuthorizedAt);

        var authorized = await service.AuthorizeResearchAsync(
            "operator",
            question.Id,
            "operator");

        Assert.True(authorized.ResearchAuthorized);
        Assert.NotNull(authorized.AuthorizedAt);
        Assert.Equal("operator", authorized.AuthorizedBy);
    }

    [Fact]
    public async Task answered_question_requires_summary_and_closes()
    {
        var store = new InMemoryNebulaOpenQuestionStore();
        var service = CreateService(store);
        var question = await CreateOperatorQuestionAsync(service);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.ChangeStatusAsync(
                "operator",
                question.Id,
                NebulaOpenQuestionStatus.Answered));

        var answered = await service.ChangeStatusAsync(
            "operator",
            question.Id,
            NebulaOpenQuestionStatus.Answered,
            "A resposta esta no README e nos testes.");

        Assert.Equal(NebulaOpenQuestionStatus.Answered, answered.Status);
        Assert.Equal("A resposta esta no README e nos testes.", answered.AnswerSummary);
        Assert.NotNull(answered.ClosedAt);
    }

    [Fact]
    public async Task abandoned_question_can_be_reopened()
    {
        var store = new InMemoryNebulaOpenQuestionStore();
        var service = CreateService(store);
        var question = await CreateOperatorQuestionAsync(service);

        var abandoned = await service.ChangeStatusAsync(
            "operator",
            question.Id,
            NebulaOpenQuestionStatus.Abandoned);
        Assert.Equal(NebulaOpenQuestionStatus.Abandoned, abandoned.Status);
        Assert.NotNull(abandoned.ClosedAt);

        var reopened = await service.ChangeStatusAsync(
            "operator",
            question.Id,
            NebulaOpenQuestionStatus.Open);
        Assert.Equal(NebulaOpenQuestionStatus.Open, reopened.Status);
        Assert.Null(reopened.ClosedAt);
    }

    [Fact]
    public async Task related_objective_must_belong_to_the_same_user()
    {
        var objectiveStore = new InMemoryNebulaObjectiveStore();
        var objectiveService = new NebulaObjectiveService(objectiveStore);
        var objective = await objectiveService.CreateIfAbsentAsync(new NebulaObjective(
            Guid.NewGuid(),
            "Pesquisar cache",
            NebulaObjectiveOrigin.UserDelegated,
            NebulaObjectiveStatus.Ready,
            "Responder a pergunta aberta.",
            DateTimeOffset.UtcNow,
            UserId: "another-user"));
        var service = CreateService(
            new InMemoryNebulaOpenQuestionStore(),
            objectiveService);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.CreateAsync(
                "operator",
                "/workspace",
                "Pergunta ligada a objetivo de outro usuario.",
                "Teste de isolamento.",
                "Nao permitir vinculo cruzado.",
                relatedObjectiveId: objective.Id));
    }

    [Fact]
    public async Task deleting_question_is_scoped_to_user()
    {
        var store = new InMemoryNebulaOpenQuestionStore();
        var service = CreateService(store);
        var question = await CreateOperatorQuestionAsync(service);

        Assert.False(await service.DeleteAsync("other-user", question.Id));
        Assert.True(await service.DeleteAsync("operator", question.Id));
        Assert.Empty(await store.GetRecentAsync("operator"));
    }

    private static NebulaOpenQuestionService CreateService(
        INebulaOpenQuestionStore store,
        NebulaObjectiveService? objectiveService = null) =>
        new(store, objectiveService);

    private static Task<NebulaOpenQuestion> CreateOperatorQuestionAsync(
        NebulaOpenQuestionService service) =>
        service.CreateAsync(
            "operator",
            "/workspace",
            "Como o cache de documentacao e invalidado?",
            "Evitar conhecimento obsoleto.",
            "Responder com a regra e a fonte.",
            authorizedBy: "operator");
}
