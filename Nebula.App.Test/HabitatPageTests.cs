using Bunit;

using Microsoft.Extensions.DependencyInjection;

using Moq;

using Nebula.Agent;
using Nebula.App.Shared.Pages;
using Nebula.Core.Agent;
using Nebula.Core.Autonomy;
using Nebula.Core.Identity;
using Nebula.Core.Interactions;
using Nebula.Habitat;
using Nebula.Services.Identity;

namespace Nebula.App.Test;

public sealed class HabitatPageTests : HomePageTestContext
{
    [Fact]
    public async Task habitat_shows_real_working_presence_and_blocks_unconfirmed_task()
    {
        var manager = new Mock<IManager>().Object;
        var llama = new Mock<Nebula.Llama.Client.ILlamaClient>();
        llama.SetupGet(client => client.SelectedModel).Returns("test-model");
        llama.Setup(client => client.GetInstalledModelsAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        RegisterPageServices(manager, llama.Object);

        var jobStore = new Mock<IAutonomyJobStore>();
        jobStore
            .Setup(store => store.GetActiveAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        var runStore = new Mock<IAgentRunStore>();
        runStore
            .Setup(store => store.GetRunsAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        var notificationStore = new Mock<IAutonomyNotificationStore>();
        notificationStore
            .Setup(store => store.GetRecentAsync(
                It.IsAny<string>(),
                It.IsAny<int>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        var objectiveStore = new Mock<INebulaObjectiveStore>();

        Services.AddSingleton(jobStore.Object);
        Services.AddSingleton(runStore.Object);
        Services.AddSingleton(notificationStore.Object);
        Services.AddSingleton(objectiveStore.Object);
        Services.AddSingleton(TimeProvider.System);
        Services.AddScoped<HabitatSnapshotService>();
        Services.AddScoped<IHabitatActionExecutor, NoopHabitatActionExecutor>();
        Services.AddScoped<HabitatInteractionService>();

        var presenceStore = Services.GetRequiredService<INebulaPresenceStore>();
        var workspace = Services.GetRequiredService<Nebula.App.Shared.State.NebulaWorkspaceState>().ResolvedWorkspace.Root;
        var now = DateTimeOffset.UtcNow;
        await presenceStore.SaveAsync(new NebulaPresenceRecord(
            NebulaPresenceScope.Create("default", workspace, "agent-runner"),
            new NebulaPresenceState(
                NebulaPresenceStatus.Working,
                "build",
                "run:1",
                now,
                now,
                "Executando build real",
                now)));

        var component = Render<Nebula.App.Shared.Pages.Habitat>();

        component.WaitForAssertion(() =>
        {
            Assert.Contains("trabalhando", component.Markup);
            Assert.Contains("Escritorio", component.Markup);
            Assert.Contains("Executando build real", component.Markup);
        });

        component.FindAll("button")
            .Single(button => button.TextContent.Trim() == "Terminal")
            .Click();

        component.FindAll("button")
            .Last(button => button.TextContent.Trim() == "Delegar tarefa")
            .Click();

        component.WaitForAssertion(() =>
            Assert.Contains("Marque a confirmacao antes de delegar", component.Markup));
    }

    private sealed class NoopHabitatActionExecutor : IHabitatActionExecutor
    {
        public Task<HabitatActionResult> SubmitTaskAsync(
            string prompt,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new HabitatActionResult(true, "ok"));

        public Task<HabitatActionResult> RunObjectiveAsync(
            Guid objectiveId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new HabitatActionResult(true, "ok"));
    }
}
