using Bunit;

using Microsoft.Extensions.DependencyInjection;

using Moq;

using Nebula.App.Shared.Pages;
using Nebula.Core.Capabilities;
using Nebula.Core.Integrations;

namespace Nebula.App.Test;

public sealed class CapabilitiesPageTests : HomePageTestContext
{
    [Fact]
    public void capabilities_page_lists_tools_and_local_calendar_events()
    {
        var manager = new Mock<Nebula.Agent.IManager>().Object;
        var llama = new Mock<Nebula.Llama.Client.ILlamaClient>();
        llama.SetupGet(client => client.SelectedModel).Returns("test-model");
        llama.Setup(client => client.GetInstalledModelsAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        RegisterPageServices(manager, llama.Object);

        var catalog = new Mock<INebulaCapabilityCatalog>();
        catalog
            .Setup(service => service.ListAsync(
                It.IsAny<string>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new NebulaCapability(
                    "agent.browser",
                    "Browser write",
                    "Approval-gated HTTP write and upload.",
                    NebulaCapabilityKind.AgentTool,
                    true,
                    true,
                    ["workspace.read"],
                    "agent-tools")
            ]);
        Services.AddSingleton(catalog.Object);

        var calendar = new Mock<ICalendarConnector>();
        calendar.SetupGet(connector => connector.Enabled).Returns(true);
        calendar.SetupGet(connector => connector.GrantedScopes)
            .Returns([NebulaCalendarOptions.ReadScope, NebulaCalendarOptions.WriteScope]);
        calendar
            .Setup(connector => connector.GetAccessAsync(
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new NebulaCalendarAccessState(false));
        calendar
            .Setup(connector => connector.ListAsync(
                It.IsAny<string>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new NebulaCalendarEvent(
                    Guid.NewGuid(),
                    "default",
                    "Reuniao",
                    null,
                    DateTimeOffset.UtcNow.AddDays(1),
                    DateTimeOffset.UtcNow.AddDays(1).AddHours(1),
                    false,
                    "Sala 1",
                    DateTimeOffset.UtcNow)
            ]);
        Services.AddSingleton(calendar.Object);

        var component = Render<Capabilities>();

        component.WaitForAssertion(() =>
        {
            Assert.Contains("Browser write", component.Markup);
            Assert.Contains("Exige aprovacao", component.Markup);
            Assert.Contains("Reuniao", component.Markup);
            Assert.Contains("Sala 1", component.Markup);
            Assert.Contains("Lembretes locais", component.Markup);
            Assert.Contains("Revogar acesso", component.Markup);
        });
    }

    [Fact]
    public void capabilities_page_shows_restore_when_calendar_is_revoked()
    {
        var manager = new Mock<Nebula.Agent.IManager>().Object;
        var llama = new Mock<Nebula.Llama.Client.ILlamaClient>();
        llama.SetupGet(client => client.SelectedModel).Returns("test-model");
        llama.Setup(client => client.GetInstalledModelsAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        RegisterPageServices(manager, llama.Object);

        var catalog = new Mock<INebulaCapabilityCatalog>();
        catalog
            .Setup(service => service.ListAsync(
                It.IsAny<string>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        Services.AddSingleton(catalog.Object);

        var calendar = new Mock<ICalendarConnector>();
        calendar.SetupGet(connector => connector.Enabled).Returns(true);
        calendar.SetupGet(connector => connector.GrantedScopes)
            .Returns([NebulaCalendarOptions.ReadScope, NebulaCalendarOptions.WriteScope]);
        calendar
            .Setup(connector => connector.GetAccessAsync(
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new NebulaCalendarAccessState(
                true,
                DateTimeOffset.UtcNow,
                "operator request"));
        Services.AddSingleton(calendar.Object);

        var component = Render<Capabilities>();

        component.WaitForAssertion(() =>
        {
            Assert.Contains("Revogado", component.Markup);
            Assert.Contains("operator request", component.Markup);
            Assert.Contains("Restaurar acesso", component.Markup);
            Assert.DoesNotContain("Criar evento", component.Markup);
        });
    }
}
