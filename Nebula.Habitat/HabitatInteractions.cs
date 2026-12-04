namespace Nebula.Habitat;

public sealed record HabitatActionResult(
    bool Executed,
    string Message,
    string? Route = null)
{
    public static HabitatActionResult Navigate(string route) =>
        new(false, "Navegacao aberta sem executar acoes.", route);

    public static HabitatActionResult Blocked(string message) =>
        new(false, message);
}

public sealed record HabitatActionRequest(
    bool Confirmed,
    string? Prompt = null,
    Guid? ObjectiveId = null);

/// <summary>
/// Executes real Habitat interactions. Implementations must route task actions
/// through the normal agent pipeline (policy, approval, audit) and must never
/// call shell/file primitives directly.
/// </summary>
public interface IHabitatActionExecutor
{
    Task<HabitatActionResult> SubmitTaskAsync(
        string prompt,
        CancellationToken cancellationToken = default);

    Task<HabitatActionResult> RunObjectiveAsync(
        Guid objectiveId,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Enforces the interaction contract: navigation is side-effect free and every
/// tool-executing interaction requires explicit confirmation.
/// </summary>
public sealed class HabitatInteractionService(IHabitatActionExecutor? executor = null)
{
    private static readonly HabitatScene Scene = HabitatSceneCatalog.Create();

    public async Task<HabitatActionResult> InvokeAsync(
        HabitatObject habitatObject,
        HabitatInteraction interaction,
        HabitatActionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(habitatObject);
        ArgumentNullException.ThrowIfNull(interaction);
        ArgumentNullException.ThrowIfNull(request);

        if (!IsKnownInteraction(habitatObject, interaction))
        {
            return HabitatActionResult.Blocked("Interacao desconhecida; nada foi executado.");
        }

        if (interaction.Kind == HabitatInteractionKind.Navigate)
        {
            return HabitatActionResult.Navigate(interaction.Target);
        }

        if (interaction.Kind == HabitatInteractionKind.OpenNotifications)
        {
            return HabitatActionResult.Navigate("/autonomy");
        }

        if (interaction.RequiresConfirmation && !request.Confirmed)
        {
            return HabitatActionResult.Blocked(
                "Esta interacao executa uma acao real e exige confirmacao explicita.");
        }

        if (executor is null)
        {
            return HabitatActionResult.Blocked(
                "Nenhum executor de acoes esta disponivel neste host.");
        }

        return interaction.Kind switch
        {
            HabitatInteractionKind.SubmitTask => string.IsNullOrWhiteSpace(request.Prompt)
                ? HabitatActionResult.Blocked("Informe a tarefa antes de delegar.")
                : await executor.SubmitTaskAsync(request.Prompt.Trim(), cancellationToken),
            HabitatInteractionKind.RunObjective => request.ObjectiveId is null
                ? HabitatActionResult.Blocked("Selecione um objetivo antes de executar.")
                : await executor.RunObjectiveAsync(request.ObjectiveId.Value, cancellationToken),
            _ => HabitatActionResult.Blocked("Interacao sem executor.")
        };
    }

    private static bool IsKnownInteraction(
        HabitatObject habitatObject,
        HabitatInteraction interaction) =>
        Scene.FindObject(habitatObject.Id) is { } known
        && known.Interactions.Any(candidate =>
            candidate.Kind == interaction.Kind
            && string.Equals(candidate.Label, interaction.Label, StringComparison.Ordinal)
            && string.Equals(candidate.Target, interaction.Target, StringComparison.Ordinal));
}
