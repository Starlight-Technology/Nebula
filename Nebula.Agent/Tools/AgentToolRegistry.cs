using Nebula.Core.Operations;

namespace Nebula.Agent.Tools;

public enum AgentToolExecutionKind
{
    Operation,
    FileEdit,
    Glob,
    Grep
}

public enum AgentToolParameterType
{
    String = 0,
    Integer = 1,
    Boolean = 2,
    Path = 3,
    Array = 4,
    Object = 5,
    Enum = 6
}

public enum AgentToolRisk
{
    Low = 0,
    Medium = 1,
    High = 2,
    Critical = 3
}

public sealed record AgentToolParameterDefinition(
    string Name,
    string Description,
    bool Required,
    AgentToolParameterType Type = AgentToolParameterType.String,
    IReadOnlyList<string>? AllowedValues = null);

public sealed record AgentToolDefinition(
    string Name,
    string Description,
    OperationKind OperationKind,
    AgentToolExecutionKind ExecutionKind,
    IReadOnlyList<AgentToolParameterDefinition> Parameters,
    bool ReadOnly = false,
    AgentToolRisk Risk = AgentToolRisk.Medium,
    int TimeoutSeconds = 0,
    bool SupportsCancellation = true,
    bool IsIdempotent = false,
    IReadOnlyList<string>? Preconditions = null,
    string Provenance = "builtin")
{
    public IReadOnlyList<string> EffectivePreconditions => Preconditions ?? [];
}

public interface IAgentToolRegistry
{
    IReadOnlyList<AgentToolDefinition> Definitions { get; }

    AgentToolDefinition? Find(string? name);
}

public sealed class AgentToolRegistry : IAgentToolRegistry
{
    private static readonly AgentToolDefinition[] Tools =
    [
        new(
            "read",
            "Read a text file from the workspace or an allowed path.",
            OperationKind.FileRead,
            AgentToolExecutionKind.Operation,
            [
                new("targetPath", "Absolute file path.", true, AgentToolParameterType.Path)
            ],
            ReadOnly: true,
            Risk: AgentToolRisk.Low,
            IsIdempotent: true,
            Preconditions: ["The target must be a readable text file."]),
        new(
            "write",
            "Create or overwrite a single text/data file with complete content.",
            OperationKind.FileWrite,
            AgentToolExecutionKind.Operation,
            [
                new("targetPath", "Absolute file path.", true, AgentToolParameterType.Path),
                new("content", "Complete file content.", true, AgentToolParameterType.String)
            ],
            Risk: AgentToolRisk.Medium,
            Preconditions:
            [
                "The content must be complete; placeholders are rejected.",
                "Sensitive paths (.env, credentials, keys) are blocked."
            ]),
        new(
            "edit",
            "Replace an exact, unique string in an existing file.",
            OperationKind.FileWrite,
            AgentToolExecutionKind.FileEdit,
            [
                new("targetPath", "Absolute file path.", true, AgentToolParameterType.Path),
                new("oldString", "Exact text to replace; must appear once.", true, AgentToolParameterType.String),
                new("newString", "Replacement text; empty deletes the match.", true, AgentToolParameterType.String)
            ],
            Risk: AgentToolRisk.Medium,
            Preconditions: ["oldString must appear exactly once in the target file."]),
        new(
            "patch",
            "Create or overwrite multiple files in one planned patch.",
            OperationKind.PlannedPatch,
            AgentToolExecutionKind.Operation,
            [
                new("targetPath", "Root directory for relative paths.", true, AgentToolParameterType.Path),
                new("plannedFiles", "Array of {path, content} objects.", true, AgentToolParameterType.Array)
            ],
            Risk: AgentToolRisk.High,
            Preconditions:
            [
                "Every path is relative to targetPath and must stay inside the workspace.",
                "The whole patch is reviewed before any file is written."
            ]),
        new(
            "shell",
            "Run a terminal command through the safety pipeline.",
            OperationKind.TerminalCommand,
            AgentToolExecutionKind.Operation,
            [
                new("command", "Command to run.", true, AgentToolParameterType.String)
            ],
            Risk: AgentToolRisk.High,
            SupportsCancellation: true,
            Preconditions:
            [
                "The command must be non-interactive.",
                "Network, package installs and privileged operations require approval."
            ]),
        new(
            "scaffold",
            "Create a project from a curated template.",
            OperationKind.ProjectScaffold,
            AgentToolExecutionKind.Operation,
            [
                new("templateId", "Template id from the catalog.", true, AgentToolParameterType.String),
                new("targetPath", "Project directory.", true, AgentToolParameterType.Path)
            ],
            Risk: AgentToolRisk.Medium,
            IsIdempotent: false,
            Preconditions: ["The template id must exist in the catalog."]),
        new(
            "migration",
            "List, create or apply a database migration.",
            OperationKind.Migration,
            AgentToolExecutionKind.Operation,
            [
                new(
                    "migrationAction",
                    "Create, Apply or List.",
                    true,
                    AgentToolParameterType.Enum,
                    ["Create", "Apply", "List"])
            ],
            Risk: AgentToolRisk.Critical,
            Preconditions:
            [
                "Create and Apply always require one-time manual approval.",
                "Migration names may contain only letters, digits and underscores."
            ]),
        new(
            "research",
            "Search the web or fetch a public page for read-only research.",
            OperationKind.Research,
            AgentToolExecutionKind.Operation,
            [
                new("url", "Absolute public HTTP/HTTPS page to fetch.", false, AgentToolParameterType.String),
                new("query", "Search query; used when url is absent.", false, AgentToolParameterType.String),
                new("maxResults", "Optional search result limit.", false, AgentToolParameterType.Integer)
            ],
            ReadOnly: true,
            Risk: AgentToolRisk.Low,
            IsIdempotent: true,
            Preconditions:
            [
                "Only public HTTP/HTTPS hosts are allowed; loopback, private, link-local and metadata addresses are blocked.",
                "The tool is read-only (GET/search); forms, uploads, purchases, publication and data submission are not supported."
            ]),
        new(
            "browser",
            "Submit an approval-gated HTTP form, upload, publication or data-submission request.",
            OperationKind.WebRequest,
            AgentToolExecutionKind.Operation,
            [
                new(
                    "method",
                    "HTTP write method: Post, Put, Patch or Delete.",
                    true,
                    AgentToolParameterType.Enum,
                    ["Post", "Put", "Patch", "Delete"]),
                new("url", "Absolute public HTTP/HTTPS endpoint.", true, AgentToolParameterType.String),
                new("body", "Optional request body.", false, AgentToolParameterType.String),
                new("contentType", "Optional body content type.", false, AgentToolParameterType.String),
                new("uploadPath", "Optional workspace file for a multipart upload.", false, AgentToolParameterType.Path),
                new("uploadFieldName", "Optional multipart field name for the upload.", false, AgentToolParameterType.String)
            ],
            ReadOnly: false,
            Risk: AgentToolRisk.High,
            IsIdempotent: false,
            Preconditions:
            [
                "Every call requires explicit manual approval; auto-approval and allowlists never apply.",
                "Only public HTTP/HTTPS hosts are allowed; redirects are not followed.",
                "Uploads are limited to one non-sensitive file inside the workspace.",
                "The request body is shown for review; never include secrets."
            ]),
        new(
            "calendar",
            "List, create or delete local calendar events granted by explicit scopes.",
            OperationKind.Calendar,
            AgentToolExecutionKind.Operation,
            [
                new(
                    "calendarAction",
                    "List, Create or Delete.",
                    true,
                    AgentToolParameterType.Enum,
                    ["List", "Create", "Delete"]),
                new("title", "Event title for Create.", false, AgentToolParameterType.String),
                new("startsAt", "Event start as ISO-8601 for Create.", false, AgentToolParameterType.String),
                new("endsAt", "Event end as ISO-8601 for Create.", false, AgentToolParameterType.String),
                new("description", "Optional event description.", false, AgentToolParameterType.String),
                new("location", "Optional event location.", false, AgentToolParameterType.String),
                new("allDay", "Whether the event is all-day.", false, AgentToolParameterType.Boolean),
                new("eventId", "Event id for Delete.", false, AgentToolParameterType.String)
            ],
            ReadOnly: false,
            Risk: AgentToolRisk.Medium,
            IsIdempotent: false,
            Preconditions:
            [
                "The local calendar connector must be enabled with the matching scope.",
                "Create and Delete always require explicit manual approval."
            ]),
        new(
            "glob",
            "Find files by glob pattern inside the workspace.",
            OperationKind.FileRead,
            AgentToolExecutionKind.Glob,
            [
                new("pattern", "Glob pattern, e.g. src/**/*.cs.", true, AgentToolParameterType.String),
                new("targetPath", "Optional root directory; defaults to the workspace.", false, AgentToolParameterType.Path),
                new("maxResults", "Optional result limit.", false, AgentToolParameterType.Integer)
            ],
            ReadOnly: true,
            Risk: AgentToolRisk.Low,
            IsIdempotent: true,
            Preconditions: ["Searches are bounded and skip bin/obj/node_modules/.git."]),
        new(
            "grep",
            "Search text files by regular expression inside the workspace.",
            OperationKind.FileRead,
            AgentToolExecutionKind.Grep,
            [
                new("pattern", "Regular expression.", true, AgentToolParameterType.String),
                new("include", "Optional glob filter, e.g. **/*.cs.", false, AgentToolParameterType.String),
                new("targetPath", "Optional root directory; defaults to the workspace.", false, AgentToolParameterType.Path),
                new("maxResults", "Optional result limit.", false, AgentToolParameterType.Integer)
            ],
            ReadOnly: true,
            Risk: AgentToolRisk.Low,
            IsIdempotent: true,
            Preconditions: ["Searches are bounded and skip bin/obj/node_modules/.git."])
    ];

    public IReadOnlyList<AgentToolDefinition> Definitions => Tools;

    public AgentToolDefinition? Find(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        return Tools.FirstOrDefault(tool =>
            string.Equals(tool.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
    }
}
