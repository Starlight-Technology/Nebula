using System.Security.Cryptography;
using System.Text;

using Nebula.Agent.Tools;
using Nebula.Core.Capabilities;
using Nebula.Core.Computer;
using Nebula.Core.Credentials;
using Nebula.Core.Integrations;
using Nebula.Services.Capabilities;
using Nebula.Services.Computer;
using Nebula.Services.Credentials;
using Nebula.Services.Integrations;

namespace Nebula.Agent.Test.Capabilities;

public sealed class CapabilityCatalogTest : IDisposable
{
    private readonly string root = Path.Combine(
        Path.GetTempPath(),
        "nebula-capability-tests",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task calendar_connector_requires_opt_in_and_scopes()
    {
        var computerService = CreateComputerService();
        var readOnly = new LocalCalendarConnector(
            computerService,
            new NebulaCalendarOptions(true, [NebulaCalendarOptions.ReadScope]));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            readOnly.CreateAsync(
                "user-1",
                new NebulaCalendarEventRequest(
                    "Planning",
                    DateTimeOffset.UtcNow.AddHours(1),
                    DateTimeOffset.UtcNow.AddHours(2))));

        var disabled = new LocalCalendarConnector(
            computerService,
            new NebulaCalendarOptions(false, []));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            disabled.ListAsync(
                "user-1",
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow.AddDays(1)));

        var connector = new LocalCalendarConnector(
            computerService,
            new NebulaCalendarOptions(
                true,
                [NebulaCalendarOptions.ReadScope, NebulaCalendarOptions.WriteScope]));
        var created = await connector.CreateAsync(
            "user-1",
            new NebulaCalendarEventRequest(
                "Planning",
                DateTimeOffset.UtcNow.AddHours(1),
                DateTimeOffset.UtcNow.AddHours(2),
                Description: "Review phase 17",
                Location: "desk"));

        var listed = await connector.ListAsync(
            "user-1",
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow.AddDays(1));
        Assert.Single(listed);
        Assert.Equal(created.Id, listed[0].Id);
        Assert.Equal("Planning", listed[0].Title);

        await connector.DeleteAsync("user-1", created.Id);
        Assert.Empty(await connector.ListAsync(
            "user-1",
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow.AddDays(1)));
    }

    [Fact]
    public async Task capability_catalog_combines_core_and_agent_tools_without_secrets()
    {
        var computerService = CreateComputerService();
        var cipher = new AesGcmCredentialCipher(
            Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
        var vault = new CredentialVault(
            new InMemoryCredentialStore(),
            cipher,
            TimeProvider.System);
        var credential = await vault.CreateAsync(new NebulaCredentialCreateRequest(
            "user-1",
            "api",
            NebulaCredentialKind.ApiKey,
            Encoding.UTF8.GetBytes("catalog-secret-value")));
        var calendar = new LocalCalendarConnector(
            computerService,
            new NebulaCalendarOptions(
                true,
                [NebulaCalendarOptions.ReadScope, NebulaCalendarOptions.WriteScope]));
        var catalog = new NebulaCapabilityCatalog(
        [
            new NebulaCoreCapabilityProvider(computerService, vault, calendar),
            new NebulaAgentCapabilityProvider(new AgentToolRegistry())
        ]);

        var capabilities = await catalog.ListAsync("user-1", root);

        Assert.Contains(capabilities, item => item.Id == "computer.execute");
        Assert.Contains(capabilities, item => item.Id == "credential.use" && item.Enabled);
        Assert.Contains(capabilities, item => item.Id == "calendar.local" && item.Enabled);
        Assert.Contains(capabilities, item => item.Id == "agent.tool.shell");
        Assert.DoesNotContain(
            capabilities.SelectMany(item => item.Scopes),
            scope => scope.Contains("catalog-secret-value", StringComparison.Ordinal));
        Assert.DoesNotContain(
            capabilities.Select(item => item.Description),
            description => description.Contains("catalog-secret-value", StringComparison.Ordinal));

        var found = await catalog.FindAsync("agent.tool.shell", "user-1", root);
        Assert.NotNull(found);
        Assert.Equal(NebulaCapabilityKind.AgentTool, found!.Kind);
        Assert.True(found.RequiresApproval);
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private NebulaComputerService CreateComputerService() =>
        new(new NebulaComputerOptions
        {
            Enabled = true,
            RootPath = root,
            DefaultProfile = NebulaComputerProfile.IsolatedLab
        });
}
