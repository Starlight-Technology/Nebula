using Nebula.Agent.Domain;
using Nebula.Core.Agent;
using Nebula.Core.Commands;
using Nebula.Core.Interactions;
using Nebula.Core.Operations;
using Nebula.Core.Projects;
using Nebula.Core.Safety;

namespace Nebula.Agent;

public class ConversationTurn
{
    public Guid ConversationId { get; set; }

    public Guid RequestId { get; set; }

    public string Prompt { get; set; } = string.Empty;

    public InteractionMode Mode { get; set; }

    public string ModelName { get; set; } = string.Empty;

    public string Classification { get; set; } = string.Empty;

    public string SelectedAgentId { get; set; } = string.Empty;

    public string SelectedAgentName { get; set; } = string.Empty;

    public string Response { get; set; } = string.Empty;

    public string? Reasoning { get; set; }

    public string? FinalReport { get; set; }

    public List<CommandExecution> Commands { get; set; } = [];

    public List<ExecutionHistoryEntry> ExecutionHistory { get; set; } = [];

    public List<ExecutionEvidence> Evidence { get; set; } = [];

    public ActionExecutionStatus? ActionStatus { get; set; }

    public List<ActionExecutionEvent> ActionEvents { get; set; } = [];

    public string CurrentPlan { get; set; } = string.Empty;

    public List<AgentArtifactRecord> Artifacts { get; set; } = [];

    public List<AgentApprovalRecord> Approvals { get; set; } = [];

    /// <summary>
    /// Architecture options compared before a large change, when the agent
    /// provided an <c>architectureComparison</c>.
    /// </summary>
    public List<ArchitectureOption> ArchitectureOptions { get; set; } = [];

    /// <summary>
    /// True when this turn was produced in dry-run (preview) mode without
    /// executing or writing anything.
    /// </summary>
    public bool IsDryRun { get; set; }

    public bool IsCancelled { get; set; }
}

public class CommandExecution
{
    public Guid StepId { get; set; } = Guid.NewGuid();

    public OperationKind OperationKind { get; set; } =
        OperationKind.TerminalCommand;

    public int Attempt { get; set; } = 1;

    public int Id { get; set; }

    public string Objective { get; set; } = string.Empty;

    public string Run { get; set; } = string.Empty;

    public string OriginalCommand { get; set; } = string.Empty;

    public string ResolvedFileName { get; set; } = string.Empty;

    public string ResolvedArguments { get; set; } = string.Empty;

    public OperatingSystemKind OperatingSystem { get; set; }

    public ShellKind Shell { get; set; }

    public IReadOnlyList<string> ResolutionReasons { get; set; } = [];

    public string WorkingDirectory { get; set; } = string.Empty;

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

    public string? ContentHash { get; set; }

    public string ClassificationSource { get; set; } = string.Empty;

    public double ClassificationConfidence { get; set; }

    public CommandSafetyDecisionType? SafetyDecision { get; set; }

    public bool ApprovedByUser { get; set; }

    public bool AutoApproved { get; set; }

    public bool Sandboxed { get; set; }

    /// <summary>
    /// True when the command ran through the isolated Nebula computer instead of
    /// the host shell.
    /// </summary>
    public bool Computerized { get; set; }

    /// <summary>
    /// Tool contract metadata recorded with the execution result.
    /// </summary>
    public string? ToolName { get; set; }

    public string? ToolRisk { get; set; }

    public int? ToolTimeoutSeconds { get; set; }

    public bool? ToolIdempotent { get; set; }

    /// <summary>
    /// True after dispatch begins and until the action returns a durable result.
    /// Prevents automatic replay when a worker crashes mid-action.
    /// </summary>
    public bool OutcomeUnknown { get; set; }

    public string? ToolProvenance { get; set; }

    /// <summary>
    /// True when this entry is a dry-run preview: nothing was executed or written.
    /// </summary>
    public bool IsDryRun { get; set; }

    /// <summary>
    /// Intent attributed by the safety classifier that produced <see cref="SafetyDecision"/>.
    /// </summary>
    public CommandIntent? Intent { get; set; }

    public bool Required { get; set; } = true;

    public bool IsCorrect { get; set; }

    public bool IsSafe { get; set; }

    public bool PassedLocalSafety { get; set; }

    public bool Executed { get; set; }

    public bool Skipped { get; set; }

    public string StandardOutput { get; set; } = string.Empty;

    public string StandardError { get; set; } = string.Empty;

    public int? ExitCode { get; set; }

    public DateTimeOffset? ExecutedAt { get; set; }

    public string? Output { get; set; }

    public string? Notes { get; set; }

    public string? Error { get; set; }
}

public enum ActionExecutionStatus
{
    Started,
    Validating,
    Planning,
    Executing,
    Retrying,
    Completed,
    Failed,
    Unsafe,
    AwaitingApproval,
    Cancelled,
    Observing,
    Correcting,
    Blocked
}

public enum ActionExecutionEventKind
{
    ReasoningSummary,
    ActionStarted,
    ActionCompleted,
    Observation,
    ErrorReflection,
    PlanRevised,
    DeduplicationBlocked,
    RetryScheduled,
    ApprovalGranted,
    Completed,
    Failed,
    Unsafe,
    ApprovalRequired,
    Cancelled,
    StreamOutput,
    ArchitectureComparison
}

public class ActionExecutionEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ActionExecutionStatus Status { get; set; }

    public ActionExecutionEventKind Kind { get; set; }

    public int Step { get; set; } = 1;

    public int Attempt { get; set; } = 1;

    public string Title { get; set; } = string.Empty;

    public string Message { get; set; } = string.Empty;

    public string? Command { get; set; }

    public string? ToolResponse { get; set; }

    public string? Error { get; set; }

    public bool IsError { get; set; }
}

public class ActionValidationResult
{
    public bool Safe { get; set; }

    public bool Allowed { get; set; }

    public bool Feasible { get; set; }

    public string Reason { get; set; } = string.Empty;

    public bool IsValid => Safe && Allowed && Feasible;
}
