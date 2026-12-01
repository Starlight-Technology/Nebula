using Bunit;

using Corona.Theming;

using Microsoft.Extensions.DependencyInjection;

using Moq;

using Nebula.Agent.Application;
using Nebula.App.Shared.Pages;
using Nebula.Autonomy;
using Nebula.Core.Autonomy;
using Nebula.Core.Configuration;
using Nebula.Services.Autonomy;
using Nebula.Services.Identity;

namespace Nebula.App.Test;

public sealed class AutonomyPageTests : BunitContext
{
    public AutonomyPageTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddCoronaTheming(CoronaThemes.Light());

        var objectives = new InMemoryNebulaObjectiveStore();
        var control = new AutonomyControlService(
            new NebulaObjectiveService(objectives),
            objectives,
            new InMemoryAutonomyJobStore(),
            new InMemoryAutonomySettingsStore(),
            new InMemoryAutonomyNotificationStore(),
            new InMemoryWatchSubscriptionStore(),
            Mock.Of<IAgentRunOrchestrator>(),
            new NebulaRuntimeSettings { UserId = "operator" },
            new AutonomyOptions());

        Services.AddSingleton(control);
    }

    [Fact]
    public void autonomy_page_renders_worker_settings_when_loaded()
    {
        var cut = Render<Nebula.App.Shared.Pages.Autonomy>();

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Worker autonomo", cut.Markup);
            Assert.Contains("Configuracao do worker", cut.Markup);
        });
    }
}
