using System.Collections.ObjectModel;

namespace Nebula.Habitat;

public enum HabitatPlace
{
    Office,
    Library,
    Laboratory,
    Lounge,
    RestArea,
    Offline
}

public enum HabitatAvatarState
{
    Idle,
    Thinking,
    Researching,
    Working,
    Resting,
    Waiting,
    Blocked,
    Offline,
    Unknown
}

public enum HabitatObjectKind
{
    Terminal,
    Computer,
    Bookshelf,
    ExperimentBench,
    Couch,
    NotificationBoard
}

public enum HabitatInteractionKind
{
    Navigate,
    SubmitTask,
    RunObjective,
    OpenNotifications
}

public sealed record HabitatInteraction(
    string Label,
    HabitatInteractionKind Kind,
    string Target,
    bool RequiresConfirmation,
    string Description);

public sealed record HabitatObject(
    string Id,
    HabitatPlace Place,
    HabitatObjectKind Kind,
    string Label,
    IReadOnlyList<HabitatInteraction> Interactions);

public sealed record HabitatPlaceDefinition(
    HabitatPlace Place,
    string Name,
    string Description,
    Guid? ObjectiveId,
    IReadOnlyList<HabitatObject> Objects);

public sealed record HabitatScene(
    IReadOnlyList<HabitatPlaceDefinition> Places)
{
    public HabitatPlaceDefinition? Find(HabitatPlace place) =>
        Places.FirstOrDefault(candidate => candidate.Place == place);

    public HabitatObject? FindObject(string id) =>
        Places.SelectMany(place => place.Objects)
            .FirstOrDefault(candidate => string.Equals(candidate.Id, id, StringComparison.Ordinal));
}

public static class HabitatSceneCatalog
{
    public static HabitatScene Create() => new(
    [
        new HabitatPlaceDefinition(
            HabitatPlace.Office,
            "Escritorio",
            "Onde tarefas de codigo e execucao de ferramentas acontecem.",
            null,
            [
                new HabitatObject(
                    "terminal",
                    HabitatPlace.Office,
                    HabitatObjectKind.Terminal,
                    "Terminal",
                    [
                        new HabitatInteraction(
                            "Abrir execucoes",
                            HabitatInteractionKind.Navigate,
                            "/agent-runs",
                            RequiresConfirmation: false,
                            "Abre a lista de execucoes reais do agente."),
                        new HabitatInteraction(
                            "Delegar tarefa",
                            HabitatInteractionKind.SubmitTask,
                            "task",
                            RequiresConfirmation: true,
                            "Envia uma tarefa ao agente em modo Agent, sujeita a policy e aprovacao.")
                    ]),
                new HabitatObject(
                    "computer",
                    HabitatPlace.Office,
                    HabitatObjectKind.Computer,
                    "Computador",
                    [
                        new HabitatInteraction(
                            "Abrir conversa",
                            HabitatInteractionKind.Navigate,
                            "/chat",
                            RequiresConfirmation: false,
                            "Abre a conversa com o agente.")
                    ])
            ]),
        new HabitatPlaceDefinition(
            HabitatPlace.Library,
            "Biblioteca",
            "Pesquisa, documentacao e conhecimento aprendido.",
            null,
            [
                new HabitatObject(
                    "bookshelf",
                    HabitatPlace.Library,
                    HabitatObjectKind.Bookshelf,
                    "Estante de conhecimento",
                    [
                        new HabitatInteraction(
                            "Abrir configuracoes de memoria",
                            HabitatInteractionKind.Navigate,
                            "/settings",
                            RequiresConfirmation: false,
                            "Mostra conhecimento, fatos e playbooks revisaveis.")
                    ])
            ]),
        new HabitatPlaceDefinition(
            HabitatPlace.Laboratory,
            "Laboratorio",
            "Experimentos, verificacoes e diagnosticos.",
            null,
            [
                new HabitatObject(
                    "experiment-bench",
                    HabitatPlace.Laboratory,
                    HabitatObjectKind.ExperimentBench,
                    "Bancada de experimentos",
                    [
                        new HabitatInteraction(
                            "Abrir diagnostico do projeto",
                            HabitatInteractionKind.Navigate,
                            "/doctor",
                            RequiresConfirmation: false,
                            "Abre o project doctor sem executar nada.")
                    ])
            ]),
        new HabitatPlaceDefinition(
            HabitatPlace.Lounge,
            "Sala de convivencia",
            "Espera pelo operador e pausas entre tarefas.",
            null,
            [
                new HabitatObject(
                    "notification-board",
                    HabitatPlace.Lounge,
                    HabitatObjectKind.NotificationBoard,
                    "Quadro de notificacoes",
                    [
                        new HabitatInteraction(
                            "Abrir autonomia",
                            HabitatInteractionKind.Navigate,
                            "/autonomy",
                            RequiresConfirmation: false,
                            "Abre objetivos, jobs e notificacoes.")
                    ])
            ]),
        new HabitatPlaceDefinition(
            HabitatPlace.RestArea,
            "Area de descanso",
            "Estado ocioso ou em repouso, sem tarefa ativa.",
            null,
            [
                new HabitatObject(
                    "couch",
                    HabitatPlace.RestArea,
                    HabitatObjectKind.Couch,
                    "Sofa",
                    [])
            ]),
        new HabitatPlaceDefinition(
            HabitatPlace.Offline,
            "Indisponivel",
            "Nenhuma atividade real comprovada por heartbeat.",
            null,
            [])
    ]);

    public static IReadOnlyList<HabitatPlaceDefinition> All(HabitatScene scene) =>
        new ReadOnlyCollection<HabitatPlaceDefinition>(scene.Places.ToList());
}
