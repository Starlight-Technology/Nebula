namespace Nebula.Core.Capabilities;

public enum NebulaCapabilityKind
{
    Computer = 0,
    Research = 1,
    Credential = 2,
    Calendar = 3,
    Notification = 4,
    AgentTool = 5
}

/// <summary>
/// A safe, inspectable capability description shared by the Habitat, Chat,
/// Agent and autonomy worker. It never contains secret values.
/// </summary>
public sealed record NebulaCapability(
    string Id,
    string Name,
    string Description,
    NebulaCapabilityKind Kind,
    bool Enabled,
    bool RequiresApproval,
    IReadOnlyList<string> Scopes,
    string Provenance);

public interface INebulaCapabilityProvider
{
    Task<IReadOnlyList<NebulaCapability>> GetCapabilitiesAsync(
        string userId,
        string? workspace = null,
        CancellationToken cancellationToken = default);
}

public interface INebulaCapabilityCatalog
{
    Task<IReadOnlyList<NebulaCapability>> ListAsync(
        string userId,
        string? workspace = null,
        CancellationToken cancellationToken = default);

    Task<NebulaCapability?> FindAsync(
        string id,
        string userId,
        string? workspace = null,
        CancellationToken cancellationToken = default);
}
