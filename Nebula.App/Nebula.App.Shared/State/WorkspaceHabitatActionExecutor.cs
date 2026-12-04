using Nebula.Autonomy;
using Nebula.Core.Identity;
using Nebula.Habitat;

namespace Nebula.App.Shared.State;

/// <summary>
/// Bridges Habitat object interactions to real Nebula actions. Tasks are always
/// sent through the agent pipeline; objectives are only moved to Ready, never
/// executed implicitly.
/// </summary>
public sealed class WorkspaceHabitatActionExecutor(
    NebulaWorkspaceState workspace,
    AutonomyControlService autonomy) : IHabitatActionExecutor
{
    public async Task<HabitatActionResult> SubmitTaskAsync(
        string prompt,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(prompt))
        {
            return new HabitatActionResult(false, "Descreva a tarefa antes de enviar.");
        }

        await workspace.SubmitAgentPromptAsync(prompt);
        return new HabitatActionResult(
            true,
            "Tarefa enviada ao agente. Acompanhe na conversa ou no historico.",
            "/agent-runs");
    }

    public async Task<HabitatActionResult> RunObjectiveAsync(
        Guid objectiveId,
        CancellationToken cancellationToken = default)
    {
        if (objectiveId == Guid.Empty)
        {
            return new HabitatActionResult(false, "Objetivo invalido.");
        }

        await autonomy.ChangeStatusAsync(
            objectiveId,
            NebulaObjectiveStatus.Ready,
            cancellationToken);

        return new HabitatActionResult(
            true,
            "Objetivo marcado como pronto. O worker autonomo decide quando executar.",
            "/autonomy");
    }
}
