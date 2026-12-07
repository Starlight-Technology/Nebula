using Nebula.Agent.Tools;
using Nebula.Core.Capabilities;

namespace Nebula.Agent.Tools;

/// <summary>
/// Exposes the typed agent tool registry through the shared capability API so
/// Chat, Habitat and the autonomy worker describe the same tool surface.
/// </summary>
public sealed class NebulaAgentCapabilityProvider(IAgentToolRegistry toolRegistry)
    : INebulaCapabilityProvider
{
    public Task<IReadOnlyList<NebulaCapability>> GetCapabilitiesAsync(
        string userId,
        string? workspace = null,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<NebulaCapability> capabilities = toolRegistry.Definitions
            .Select(tool => new NebulaCapability(
                $"agent.tool.{tool.Name}",
                tool.Name,
                tool.Description,
                NebulaCapabilityKind.AgentTool,
                true,
                tool.Risk >= AgentToolRisk.High,
                tool.Parameters.Select(parameter => parameter.Name).ToArray(),
                tool.Provenance))
            .ToArray();
        return Task.FromResult(capabilities);
    }
}
