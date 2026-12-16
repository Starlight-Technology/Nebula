using Nebula.Core.Agent;
using Nebula.Core.Interactions;
using Nebula.Core.Operations;
using Nebula.Core.Projects;

namespace Nebula.Agent;

public sealed class AgentActionRunRequest
{
    public const int DefaultMaxSteps = int.MaxValue;

    public const int DefaultMaxRetriesPerStep = int.MaxValue;

    public Guid ConversationId { get; set; }

    public Guid RequestId { get; set; }

    /// <summary>
    /// Identifier of the persisted agent run. When set, the runner persists
    /// (upserts) the run under this id instead of creating another row keyed by
    /// the request id.
    /// </summary>
    public Guid? RunId { get; set; }

    private readonly Lock _runBinding = new();

    internal AgentActionRunRequest BindToRun(Guid runId)
    {
        lock (_runBinding)
        {
            // A previous submission can still be queued with this request.
            var bound = RunId is null ? this : (AgentActionRunRequest)MemberwiseClone();
            bound.RunId = runId;
            return bound;
        }
    }

    /// <summary>
    /// Identifier of the run that originated this one, when this request is a
    /// continuation (approved action or resumed task).
    /// </summary>
    public Guid? ParentRunId { get; set; }

    public string Prompt { get; set; } = string.Empty;

    public InteractionMode Mode { get; set; } = InteractionMode.Agent;

    public string ChatHistoryContext { get; set; } = string.Empty;

    public string ModelName { get; set; } = string.Empty;

    /// <summary>
    /// User that owns the run. Autonomy jobs set this explicitly so episodes
    /// and isolation do not depend on a UI session.
    /// </summary>
    public string UserId { get; set; } = string.Empty;

    /// <summary>Objective that originated this run, when started by autonomy.</summary>
    public Guid? ObjectiveId { get; set; }

    /// <summary>Autonomy job that originated this run, when started by autonomy.</summary>
    public Guid? AutonomyJobId { get; set; }

    /// <summary>
    /// Optional in-process accounting callback invoked after each LLM
    /// generation with prompt tokens, completion tokens, and network bytes.
    /// </summary>
    public Action<long, long, long>? UsageCallback { get; set; }

    public int? MaxSteps { get; set; }

    public int? MaxRetriesPerStep { get; set; }

    /// <summary>
    /// Optional reference workspace root the agent should work on.
    /// When null, the runner resolves the default reference workspace.
    /// </summary>
    public string? WorkspaceRoot { get; set; }

    public AgentApprovedAction? ApprovedAction { get; set; }

    /// <summary>
    /// Dry-run mode: the agent plans and previews the commands it would run
    /// (with real safety decisions) but nothing is executed or written.
    /// </summary>
    public bool DryRun { get; set; }

    /// <summary>
    /// Normalized commands already approved for this conversation. The runner
    /// skips approval for identical commands while processing this request.
    /// </summary>
    public IReadOnlyCollection<string>? ConversationApprovedCommands { get; set; }

    /// <summary>
    /// Provider mode selected for this invocation. The runtime should prefer
    /// local execution unless the user explicitly allows remote behavior.
    /// </summary>
    public Nebula.Core.Configuration.ProviderMode ProviderMode { get; set; } =
        Nebula.Core.Configuration.ProviderMode.LocalPreferred;

    /// <summary>
    /// Agent selected by the provider policy for the current task. This is the
    /// effective runtime choice used to keep local-first behaviour as default.
    /// </summary>
    public string? SelectedAgentId { get; set; }

    public string? SelectedAgentName { get; set; }

    public string? SelectedAgentDescription { get; set; }

    [Obsolete("Use MaxRetriesPerStep instead.")]
    public int? MaxRetries { get; set; }
}

public sealed class AgentApprovedAction
{
    internal string? OriginalReadPrompt { get; init; }

    public string Objective { get; set; } = string.Empty;

    public string Command { get; set; } = string.Empty;

    public OperationKind OperationKind { get; set; } =
        OperationKind.TerminalCommand;

    public string? TargetPath { get; set; }

    public IReadOnlyList<PlannedPatchFile>? PlannedFiles { get; set; }

    /// <summary>
    /// File content proposed by the agent (FileWrite/ScriptContent). Needed to
    /// replay an approved action without the LLM.
    /// </summary>
    public string? Content { get; set; }

    /// <summary>
    /// Script language of the proposed content (ScriptContent).
    /// </summary>
    public string? Language { get; set; }

    /// <summary>
    /// Template id of the proposed scaffold (ProjectScaffold).
    /// </summary>
    public string? TemplateId { get; set; }

    public MigrationAction? MigrationAction { get; set; }

    public MigrationFramework? MigrationFramework { get; set; }

    public string? MigrationName { get; set; }

    public string? MigrationContext { get; set; }

    public bool MigrationDryRun { get; set; }

    public Nebula.Core.Web.NebulaWebRequestMethod? WebMethod { get; set; }

    public string? WebUrl { get; set; }

    public string? WebBody { get; set; }

    public string? WebContentType { get; set; }

    public string? WebUploadPath { get; set; }

    public string? WebUploadFieldName { get; set; }

    public Nebula.Core.Integrations.NebulaCalendarAction? CalendarAction { get; set; }

    public string? CalendarTitle { get; set; }

    public string? CalendarDescription { get; set; }

    public string? CalendarLocation { get; set; }

    public DateTimeOffset? CalendarStartsAt { get; set; }

    public DateTimeOffset? CalendarEndsAt { get; set; }

    public bool CalendarAllDay { get; set; }

    public Guid? CalendarEventId { get; set; }

    public string? WorkingDirectory { get; set; }

    public ApprovalScope Scope { get; set; } = ApprovalScope.Once;
}
