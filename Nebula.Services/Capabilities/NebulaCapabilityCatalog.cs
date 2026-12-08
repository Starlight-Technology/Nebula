using Nebula.Core.Capabilities;

namespace Nebula.Services.Capabilities;

public sealed class NebulaCapabilityCatalog(
    IEnumerable<INebulaCapabilityProvider> providers) : INebulaCapabilityCatalog
{
    public async Task<IReadOnlyList<NebulaCapability>> ListAsync(
        string userId,
        string? workspace = null,
        CancellationToken cancellationToken = default)
    {
        var capabilities = new List<NebulaCapability>();
        foreach (var provider in providers)
        {
            capabilities.AddRange(await provider.GetCapabilitiesAsync(
                userId,
                workspace,
                cancellationToken));
        }

        return capabilities
            .GroupBy(item => item.Id, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderBy(item => item.Kind)
            .ThenBy(item => item.Id, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task<NebulaCapability?> FindAsync(
        string id,
        string userId,
        string? workspace = null,
        CancellationToken cancellationToken = default)
    {
        var capabilities = await ListAsync(userId, workspace, cancellationToken);
        return capabilities.FirstOrDefault(item =>
            string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>
/// Capabilities owned by the core/service layer: virtual computer, research,
/// credentials, calendar and notifications.
/// </summary>
public sealed class NebulaCoreCapabilityProvider(
    Nebula.Core.Computer.INebulaComputerService computerService,
    Nebula.Core.Credentials.ICredentialVault credentialVault,
    Nebula.Core.Integrations.ICalendarConnector calendarConnector)
    : INebulaCapabilityProvider
{
    public async Task<IReadOnlyList<NebulaCapability>> GetCapabilitiesAsync(
        string userId,
        string? workspace = null,
        CancellationToken cancellationToken = default)
    {
        var computer = await computerService.GetOrCreateAsync(
            userId,
            workspace,
            cancellationToken: cancellationToken);
        var calendarAccess = calendarConnector.Enabled
            ? await calendarConnector.GetAccessAsync(userId, cancellationToken)
            : new Nebula.Core.Integrations.NebulaCalendarAccessState(false);
        return
        [
            new(
                "computer.execute",
                "Computador do Nebula",
                "Executa comandos no computador virtual isolado, com mounts explicitos e quotas.",
                NebulaCapabilityKind.Computer,
                computer.Capabilities.CanExecute,
                computer.Capabilities.RequiresApproval,
                ["computer.execute"],
                "Nebula.Core.Computer"),
            new(
                "research.read",
                "Pesquisa read-only",
                "Pesquisa e le paginas publicas com protecao SSRF, sem formularios ou envio de dados.",
                NebulaCapabilityKind.Research,
                true,
                false,
                ["web.read"],
                "Nebula.Core.Safety.PublicUrlPolicy"),
            new(
                "credential.use",
                "Cofre de credenciais",
                "Usa segredos por referencia opaca e acesso mediado; nunca os expoe em prompts.",
                NebulaCapabilityKind.Credential,
                credentialVault.IsConfigured,
                true,
                ["credential.use"],
                "Nebula.Core.Credentials"),
            new(
                "calendar.local",
                "Calendario local",
                "Conector opt-in local para eventos, sem acesso a servicos externos.",
                NebulaCapabilityKind.Calendar,
                calendarConnector.Enabled && !calendarAccess.Revoked,
                false,
                calendarAccess.Revoked ? [] : calendarConnector.GrantedScopes,
                "Nebula.Services.Integrations"),
            new(
                "notification.local",
                "Notificacoes locais",
                "Notificacoes agrupadas do worker autonomo, somente leitura pelo catalogo.",
                NebulaCapabilityKind.Notification,
                true,
                false,
                ["notification.read"],
                "Nebula.Autonomy")
        ];
    }
}
