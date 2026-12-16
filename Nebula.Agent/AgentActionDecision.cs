using Nebula.Agent.Domain;
using Nebula.Core.Agent;
using Nebula.Core.Learning; // for ErrorFix
using Nebula.Core.Operations;
using Nebula.Core.Projects;

namespace Nebula.Agent;

public sealed class AgentActionDecisionRequest
{
    public string Objective { get; set; } = string.Empty;

    public string ChatHistoryContext { get; set; } = string.Empty;

    public string CurrentPlan { get; set; } = string.Empty;

    public string? PreviousActionResult { get; set; }

    public IReadOnlyList<string> Observations { get; set; } = [];

    public IReadOnlyList<ExecutionHistoryEntry> ExecutionHistory { get; set; } = [];

    /// <summary>
    /// Files already read in this run, with the fingerprint captured at read time.
    /// The planner uses it to avoid re-reading unchanged files.
    /// </summary>
    public IReadOnlyList<FileReadSnapshot> FilesRead { get; set; } = [];

    public int StepNumber { get; set; }

    public int RetryNumber { get; set; }

    /// <summary>
    /// Optional reference workspace root this decision is made for.
    /// When null, the runner falls back to the resolved default workspace.
    /// </summary>
    public string? WorkspaceRoot { get; set; }

    /// <summary>
    /// Conversation id for per-chat folder (workspace/&lt;id8&gt;/). Used to inject existing files for modify tasks.
    /// </summary>
    public Guid ConversationId { get; set; }

    /// <summary>
    /// True when this decision is a dry-run preview: nothing may be executed or written.
    /// </summary>
    public bool DryRun { get; set; }

    /// <summary>
    /// Error context from the previous failed step, including known fixes.
    /// Used to guide the agent toward proven solutions.
    /// </summary>
    public ErrorContext? ErrorContext { get; set; }
}

public sealed record ErrorContext(
    string ErrorSignature,
    string FailedCommand,
    IReadOnlyList<ErrorFix> KnownFixes,
    string Hypothesis);

public sealed class AgentActionDecision
{
    public string ReasoningSummary { get; set; } = string.Empty;

    public bool IsComplete { get; set; }

    public string CompletionMessage { get; set; } = string.Empty;

    public AgentToolAction? Action { get; set; }

    public IReadOnlyList<AgentPlanStep>? Plan { get; set; }

    /// <summary>
    /// Optional comparison of architecture options considered before a large
    /// change. Emitted before implementation so the human can review the trade-offs.
    /// </summary>
    public IReadOnlyList<ArchitectureOption>? ArchitectureComparison { get; set; }
}

public sealed class ArchitectureOption
{
    public string Name { get; set; } = string.Empty;

    public string Pros { get; set; } = string.Empty;

    public string Cons { get; set; } = string.Empty;

    public string Recommendation { get; set; } = string.Empty;

    public string Risk { get; set; } = "medium";
}

public sealed class AgentPlanStep
{
    public int Id { get; set; }

    public string Description { get; set; } = string.Empty;

    public IReadOnlyList<int> DependsOn { get; set; } = [];

    public string Status { get; set; } = "pending";

    /// <summary>
    /// Estimated risk of the step: low, medium, high or critical.
    /// </summary>
    public string Risk { get; set; } = "low";

    /// <summary>
    /// Milestones (verification gates such as build/test) of a large task.
    /// </summary>
    public bool IsCheckpoint { get; set; }
}

public sealed class AgentToolAction
{
    public string Objective { get; set; } = string.Empty;

    public string Command { get; set; } = string.Empty;

    public OperationKind OperationKind { get; set; } = OperationKind.Unknown;

    /// <summary>
    /// Optional tool name (read, write, edit, patch, shell, scaffold, migration,
    /// glob, grep). When present the runner maps it to the compatible
    /// OperationKind and the existing execution pipeline.
    /// </summary>
    public string? Tool { get; set; }

    /// <summary>
    /// Risk classification of the selected tool (low/medium/high/critical).
    /// </summary>
    public string? ToolRisk { get; set; }

    /// <summary>
    /// Per-tool execution timeout in seconds; 0 falls back to the runtime setting.
    /// </summary>
    public int? ToolTimeoutSeconds { get; set; }

    /// <summary>
    /// Whether repeating the same tool action is expected to be safe.
    /// </summary>
    public bool? ToolIdempotent { get; set; }

    /// <summary>
    /// Origin of the tool contract (for example, builtin).
    /// </summary>
    public string? ToolProvenance { get; set; }

    public string? Content { get; set; }

    public string? TargetPath { get; set; }

    public string? OldString { get; set; }

    public string? NewString { get; set; }

    public string? Pattern { get; set; }

    public string? Include { get; set; }

    /// <summary>
    /// Absolute HTTP/HTTPS URL for the read-only research/fetch tool.
    /// </summary>
    public string? Url { get; set; }

    /// <summary>
    /// Search query for the read-only research tool.
    /// </summary>
    public string? Query { get; set; }

    public int? MaxResults { get; set; }

    /// <summary>
    /// Approval-gated HTTP write method for the browser tool.
    /// </summary>
    public Nebula.Core.Web.NebulaWebRequestMethod? WebMethod { get; set; }

    /// <summary>
    /// Approval-gated HTTP request body for the browser tool.
    /// </summary>
    public string? WebBody { get; set; }

    /// <summary>
    /// Request content type for the browser tool.
    /// </summary>
    public string? WebContentType { get; set; }

    /// <summary>
    /// Optional workspace file uploaded by the browser tool.
    /// </summary>
    public string? WebUploadPath { get; set; }

    /// <summary>
    /// Multipart field name used for the uploaded file.
    /// </summary>
    public string? WebUploadFieldName { get; set; }

    /// <summary>
    /// Calendar action for the calendar tool.
    /// </summary>
    public Nebula.Core.Integrations.NebulaCalendarAction? CalendarAction { get; set; }

    public string? CalendarTitle { get; set; }

    public string? CalendarDescription { get; set; }

    public string? CalendarLocation { get; set; }

    public DateTimeOffset? CalendarStartsAt { get; set; }

    public DateTimeOffset? CalendarEndsAt { get; set; }

    public bool CalendarAllDay { get; set; }

    public Guid? CalendarEventId { get; set; }

    public string? Hypothesis { get; set; }

    public Nebula.Core.Learning.NebulaFeedbackTargetKind? FeedbackTargetKind { get; set; }

    public Nebula.Core.Learning.NebulaFeedbackAction? FeedbackAction { get; set; }

    public Guid? FeedbackTargetId { get; set; }

    public string? FeedbackComment { get; set; }

    public string? FeedbackCorrection { get; set; }

    public string? TemplateId { get; set; }

    public IReadOnlyList<PlannedPatchFile>? PlannedFiles { get; set; }

    public MigrationAction? MigrationAction { get; set; }

    public MigrationFramework? MigrationFramework { get; set; }

    public string? MigrationName { get; set; }

    public string? MigrationContext { get; set; }

    public bool MigrationDryRun { get; set; }

    public string? Language { get; set; }

    public string? WorkingDirectory { get; set; }

    public string? RetryJustification { get; set; }

    public bool RequiresSafetyReview { get; set; } = true;
}

public sealed class ErrorReflection
{
    public string Hypothesis { get; set; } = string.Empty;

    public string AlternativeAction { get; set; } = string.Empty;

    public string NextCommand { get; set; } = string.Empty;
}
