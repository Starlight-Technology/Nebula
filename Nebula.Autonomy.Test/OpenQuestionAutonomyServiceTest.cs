using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Nebula.Autonomy;
using Nebula.Core.Agent;
using Nebula.Core.Autonomy;
using Nebula.Core.Configuration;
using Nebula.Core.Identity;
using Nebula.Core.Learning;
using Nebula.Services.Autonomy;
using Nebula.Services.Identity;
using Nebula.Services.Learning;

namespace Nebula.Autonomy.Test;

public sealed class OpenQuestionAutonomyServiceTest
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Authorized_question_creates_one_proposed_objective_and_notification()
    {
        var questions = new InMemoryNebulaOpenQuestionStore();
        var questionService = new NebulaOpenQuestionService(questions);
        var question = await questionService.CreateAsync(
            "user",
            "/tmp/workspace",
            "Como reduzir o tempo de build?",
            "O build esta lento.",
            "Medir o tempo antes e depois.",
            priority: 70);
        var objectives = new InMemoryNebulaObjectiveStore();
        var notifications = new InMemoryAutonomyNotificationStore();
        var service = new OpenQuestionAutonomyService(
            questions,
            new NebulaObjectiveService(objectives),
            notifications,
            NullLogger<OpenQuestionAutonomyService>.Instance);
        var settings = CreateSettings();

        Assert.Equal(1, await service.ScanAsync(settings));
        Assert.Equal(0, await service.ScanAsync(settings));

        var suggestion = Assert.Single(await objectives.GetByStatusAsync(NebulaObjectiveStatus.Proposed));
        Assert.Equal(NebulaObjectiveOrigin.SystemSuggestion, suggestion.Origin);
        Assert.Equal("user", suggestion.UserId);
        Assert.Equal("/tmp/workspace", suggestion.WorkspaceRoot);
        Assert.Equal(70, suggestion.Priority);
        Assert.Null(suggestion.ApprovedAt);

        var stored = await questions.GetAsync("user", question.Id);
        Assert.Equal(suggestion.Id, stored!.RelatedObjectiveId);

        var notification = Assert.Single(await notifications.GetRecentAsync("user"));
        Assert.Equal(NebulaNotificationKind.Discovery, notification.Kind);
        Assert.Equal(suggestion.Id, notification.ObjectiveId);
    }

    [Fact]
    public async Task Question_without_explicit_authorization_is_ignored()
    {
        var questions = new InMemoryNebulaOpenQuestionStore();
        var questionService = new NebulaOpenQuestionService(questions);
        await questionService.CreateAsync(
            "user",
            "/tmp/workspace",
            "Pergunta sugerida pelo sistema",
            "Motivacao",
            "Criterio",
            origin: NebulaOpenQuestionOrigin.SystemSuggestion);
        var objectives = new InMemoryNebulaObjectiveStore();
        var notifications = new InMemoryAutonomyNotificationStore();
        var service = new OpenQuestionAutonomyService(
            questions,
            new NebulaObjectiveService(objectives),
            notifications,
            NullLogger<OpenQuestionAutonomyService>.Instance);

        Assert.Equal(0, await service.ScanAsync(CreateSettings()));
        Assert.Empty(await objectives.GetByStatusAsync(NebulaObjectiveStatus.Proposed));
        Assert.Empty(await notifications.GetRecentAsync("user"));
    }

    [Fact]
    public async Task Scan_is_scoped_to_the_configured_user()
    {
        var questions = new InMemoryNebulaOpenQuestionStore();
        var questionService = new NebulaOpenQuestionService(questions);
        await questionService.CreateAsync(
            "other",
            "/tmp/workspace",
            "Pergunta de outro usuario",
            "Motivacao",
            "Criterio");
        var objectives = new InMemoryNebulaObjectiveStore();
        var service = new OpenQuestionAutonomyService(
            questions,
            new NebulaObjectiveService(objectives),
            new InMemoryAutonomyNotificationStore(),
            NullLogger<OpenQuestionAutonomyService>.Instance);

        Assert.Equal(0, await service.ScanAsync(CreateSettings()));
        Assert.Empty(await objectives.GetByStatusAsync(NebulaObjectiveStatus.Proposed));
    }

    [Fact]
    public async Task Approved_objective_moves_question_to_researching()
    {
        var fixture = await CreateFixtureAsync();
        await fixture.Service.ScanAsync(CreateSettings());
        var suggestion = Assert.Single(
            await fixture.Objectives.GetByStatusAsync(NebulaObjectiveStatus.Proposed));
        await fixture.ObjectiveService.ApproveSuggestionAsync(suggestion.Id, "operator");

        Assert.Equal(1, await fixture.Service.SyncAsync(CreateSettings()));

        var stored = await fixture.Questions.GetAsync("user", fixture.Question.Id);
        Assert.Equal(NebulaOpenQuestionStatus.Researching, stored!.Status);
    }

    [Fact]
    public async Task Completed_objective_marks_question_answered_with_run_response()
    {
        var runId = Guid.NewGuid();
        var runStore = new Mock<IAgentRunStore>();
        runStore
            .Setup(store => store.GetRunAsync(runId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AgentRun(
                runId,
                Guid.NewGuid(),
                Guid.NewGuid(),
                "prompt",
                "model",
                "Completed",
                Now,
                Now,
                "O build ficou 30% mais rapido apos remover pacotes nao usados.",
                IsCancelled: false,
                Steps: [],
                Artifacts: [],
                Approvals: []));
        var fixture = await CreateFixtureAsync(runStore.Object);
        await fixture.Service.ScanAsync(CreateSettings());
        var suggestion = Assert.Single(
            await fixture.Objectives.GetByStatusAsync(NebulaObjectiveStatus.Proposed));
        var approved = await fixture.ObjectiveService.ApproveSuggestionAsync(
            suggestion.Id,
            "operator");
        await fixture.ObjectiveService.UpdateAsync(
            approved with
            {
                Status = NebulaObjectiveStatus.Completed,
                LastRunId = runId
            });

        Assert.Equal(1, await fixture.Service.SyncAsync(CreateSettings()));

        var stored = await fixture.Questions.GetAsync("user", fixture.Question.Id);
        Assert.Equal(NebulaOpenQuestionStatus.Answered, stored!.Status);
        Assert.Contains("30%", stored.AnswerSummary);
        Assert.NotNull(stored.ClosedAt);
        Assert.Contains(
            await fixture.Notifications.GetRecentAsync("user"),
            notification => notification.Kind == NebulaNotificationKind.Completed);
    }

    [Fact]
    public async Task Failed_objective_reopens_question_and_allows_a_new_suggestion()
    {
        var fixture = await CreateFixtureAsync();
        await fixture.Service.ScanAsync(CreateSettings());
        var first = Assert.Single(
            await fixture.Objectives.GetByStatusAsync(NebulaObjectiveStatus.Proposed));
        var approved = await fixture.ObjectiveService.ApproveSuggestionAsync(
            first.Id,
            "operator");
        await fixture.ObjectiveService.UpdateAsync(
            approved with { Status = NebulaObjectiveStatus.Failed });

        Assert.Equal(1, await fixture.Service.SyncAsync(CreateSettings()));

        var reopened = await fixture.Questions.GetAsync("user", fixture.Question.Id);
        Assert.Equal(NebulaOpenQuestionStatus.Open, reopened!.Status);
        Assert.Null(reopened.RelatedObjectiveId);

        Assert.Equal(1, await fixture.Service.ScanAsync(CreateSettings()));
        var second = Assert.Single(
            await fixture.Objectives.GetByStatusAsync(NebulaObjectiveStatus.Proposed));
        Assert.NotEqual(first.Id, second.Id);
        Assert.Contains(
            await fixture.Notifications.GetRecentAsync("user"),
            notification => notification.Kind == NebulaNotificationKind.Failed);
    }

    private static async Task<Fixture> CreateFixtureAsync(IAgentRunStore? runStore = null)
    {
        var questions = new InMemoryNebulaOpenQuestionStore();
        var questionService = new NebulaOpenQuestionService(questions);
        var question = await questionService.CreateAsync(
            "user",
            "/tmp/workspace",
            "Como reduzir o tempo de build?",
            "O build esta lento.",
            "Medir o tempo antes e depois.",
            priority: 70);
        var objectives = new InMemoryNebulaObjectiveStore();
        var notifications = new InMemoryAutonomyNotificationStore();
        var objectiveService = new NebulaObjectiveService(objectives);
        var service = new OpenQuestionAutonomyService(
            questions,
            objectiveService,
            notifications,
            NullLogger<OpenQuestionAutonomyService>.Instance,
            runStore);
        return new Fixture(
            questions,
            objectives,
            notifications,
            objectiveService,
            service,
            question);
    }

    private static NebulaAutonomySettings CreateSettings() =>
        NebulaAutonomySettings.CreateDefault(
            "user",
            "/tmp/workspace",
            AutonomyProfile.Standard,
            Now) with
        {
            Enabled = true,
            Paused = false
        };

    private sealed record Fixture(
        InMemoryNebulaOpenQuestionStore Questions,
        InMemoryNebulaObjectiveStore Objectives,
        InMemoryAutonomyNotificationStore Notifications,
        NebulaObjectiveService ObjectiveService,
        OpenQuestionAutonomyService Service,
        NebulaOpenQuestion Question);
}
