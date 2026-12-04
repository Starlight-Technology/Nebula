using Nebula.Habitat;

namespace Nebula.Habitat.Test;

public sealed class HabitatInteractionServiceTest
{
    private static readonly HabitatScene Scene = HabitatSceneCatalog.Create();

    [Fact]
    public async Task navigation_never_executes_an_action()
    {
        var executor = new RecordingExecutor();
        var service = new HabitatInteractionService(executor);
        var habitatObject = Scene.FindObject("terminal")!;
        var interaction = habitatObject.Interactions.First(
            candidate => candidate.Kind == HabitatInteractionKind.Navigate);

        var result = await service.InvokeAsync(
            habitatObject,
            interaction,
            new HabitatActionRequest(Confirmed: false));

        Assert.False(result.Executed);
        Assert.Equal("/agent-runs", result.Route);
        Assert.Equal(0, executor.Calls);
    }

    [Fact]
    public async Task task_action_requires_explicit_confirmation()
    {
        var executor = new RecordingExecutor();
        var service = new HabitatInteractionService(executor);
        var habitatObject = Scene.FindObject("terminal")!;
        var interaction = habitatObject.Interactions.First(
            candidate => candidate.Kind == HabitatInteractionKind.SubmitTask);

        var result = await service.InvokeAsync(
            habitatObject,
            interaction,
            new HabitatActionRequest(Confirmed: false, Prompt: "listar arquivos"));

        Assert.False(result.Executed);
        Assert.Equal(0, executor.Calls);
    }

    [Fact]
    public async Task confirmed_task_action_is_delegated_to_executor()
    {
        var executor = new RecordingExecutor();
        var service = new HabitatInteractionService(executor);
        var habitatObject = Scene.FindObject("terminal")!;
        var interaction = habitatObject.Interactions.First(
            candidate => candidate.Kind == HabitatInteractionKind.SubmitTask);

        var result = await service.InvokeAsync(
            habitatObject,
            interaction,
            new HabitatActionRequest(Confirmed: true, Prompt: "listar arquivos"));

        Assert.True(result.Executed);
        Assert.Equal(1, executor.Calls);
        Assert.Equal("listar arquivos", executor.LastPrompt);
    }

    [Fact]
    public async Task unknown_interaction_is_blocked()
    {
        var executor = new RecordingExecutor();
        var service = new HabitatInteractionService(executor);
        var habitatObject = Scene.FindObject("terminal")!;
        var forged = new HabitatInteraction(
            "Rodar tudo",
            HabitatInteractionKind.SubmitTask,
            "task",
            RequiresConfirmation: false,
            "forged");

        var result = await service.InvokeAsync(
            habitatObject,
            forged,
            new HabitatActionRequest(Confirmed: true, Prompt: "rm -rf /"));

        Assert.False(result.Executed);
        Assert.Equal(0, executor.Calls);
    }

    private sealed class RecordingExecutor : IHabitatActionExecutor
    {
        public int Calls { get; private set; }

        public string? LastPrompt { get; private set; }

        public Task<HabitatActionResult> SubmitTaskAsync(
            string prompt,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            LastPrompt = prompt;
            return Task.FromResult(new HabitatActionResult(true, "executado"));
        }

        public Task<HabitatActionResult> RunObjectiveAsync(
            Guid objectiveId,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(new HabitatActionResult(true, "objetivo"));
        }
    }
}
