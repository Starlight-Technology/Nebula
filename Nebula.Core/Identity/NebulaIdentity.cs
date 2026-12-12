using Nebula.Core.Autonomy;
using Nebula.Core.Learning;

namespace Nebula.Core.Identity;

/// <summary>
/// Versioned, operator-editable description of Nebula's stable identity.
/// Preferences learned from use and momentary state belong in separate models.
/// </summary>
public sealed record NebulaIdentityManifest(
    int SchemaVersion,
    string Name,
    string Purpose,
    string OperationalBiography,
    IReadOnlyList<string> Principles,
    IReadOnlyList<string> Boundaries,
    string CommunicationStyle,
    string Language,
    IReadOnlyList<string> Preferences,
    IReadOnlyList<AuthorizedRelationship> ImportantRelationships,
    DateTimeOffset UpdatedAt)
{
    public const int CurrentSchemaVersion = 1;

    public bool IsValid(out string error)
    {
        if (SchemaVersion != CurrentSchemaVersion)
        {
            error = $"Unsupported identity schema version: {SchemaVersion}.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(Name)
            || string.IsNullOrWhiteSpace(Purpose)
            || string.IsNullOrWhiteSpace(OperationalBiography)
            || string.IsNullOrWhiteSpace(CommunicationStyle)
            || string.IsNullOrWhiteSpace(Language))
        {
            error = "Name, purpose, operational biography, communication style, and language are required.";
            return false;
        }

        if (Name.Length > 120
            || Purpose.Length > 2000
            || OperationalBiography.Length > 4000
            || CommunicationStyle.Length > 256
            || Language.Length > 32)
        {
            error = "Identity fields exceed their supported length limits.";
            return false;
        }

        if (Principles is null || Boundaries is null || Preferences is null || ImportantRelationships is null)
        {
            error = "Identity collections must be initialized.";
            return false;
        }

        if (Principles.Count > 50
            || Boundaries.Count > 50
            || Preferences.Count > 50
            || Principles.Any(IsInvalidListValue)
            || Boundaries.Any(IsInvalidListValue)
            || Preferences.Any(IsInvalidListValue)
            || ImportantRelationships.Count > 50)
        {
            error = "Identity lists must contain at most 50 non-empty values of at most 1000 characters.";
            return false;
        }

        if (ImportantRelationships.Any(relationship =>
                relationship is null
                || !relationship.IsAuthorized
                || string.IsNullOrWhiteSpace(relationship.Label)
                || string.IsNullOrWhiteSpace(relationship.Description)
                || relationship.Label.Length > 120
                || relationship.Description.Length > 1000))
        {
            error = "Important relationships must have a label and description and be explicitly authorized by the operator.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    private static bool IsInvalidListValue(string? value) =>
        string.IsNullOrWhiteSpace(value) || value.Length > 1000;
}

public sealed record AuthorizedRelationship(
    string Label,
    string Description,
    bool IsAuthorized);

public enum NebulaPresenceStatus
{
    Idle,
    Thinking,
    Researching,
    Working,
    Resting,
    WaitingForUser,
    Blocked,
    Offline
}

/// <summary>
/// Observable operational state; it describes recorded work and is not an emotional state.
/// </summary>
public sealed record NebulaPresenceState(
    NebulaPresenceStatus Status,
    string? CurrentActivity,
    string? Context,
    DateTimeOffset ChangedAt,
    DateTimeOffset LastSeenAt,
    string Reason,
    DateTimeOffset? HeartbeatAt = null)
{
    public DateTimeOffset EffectiveLastSeen => HeartbeatAt ?? LastSeenAt;

    public bool IsValid(out string error)
    {
        if (!Enum.IsDefined(Status))
        {
            error = "The presence status is unknown.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(Reason) || Reason.Length > 1000)
        {
            error = "A presence state must include the reason for its current status.";
            return false;
        }

        if (LastSeenAt < ChangedAt)
        {
            error = "LastSeenAt cannot be earlier than ChangedAt.";
            return false;
        }

        if (HeartbeatAt is { } heartbeat && heartbeat < ChangedAt)
        {
            error = "HeartbeatAt cannot be earlier than ChangedAt.";
            return false;
        }

        if (Status is NebulaPresenceStatus.Thinking or NebulaPresenceStatus.Researching or NebulaPresenceStatus.Working
            && string.IsNullOrWhiteSpace(CurrentActivity))
        {
            error = $"Status '{Status}' requires a current activity.";
            return false;
        }

        if (CurrentActivity is { Length: > 256 } || Context is { Length: > 512 })
        {
            error = "Presence activity and context exceed their supported length limits.";
            return false;
        }

        error = string.Empty;
        return true;
    }
}

public interface INebulaStateStore
{
    Task<NebulaIdentityManifest?> GetIdentityAsync(CancellationToken cancellationToken = default);

    Task SaveIdentityAsync(
        NebulaIdentityManifest manifest,
        CancellationToken cancellationToken = default,
        string source = "operator");

    Task<NebulaPresenceState?> GetPresenceAsync(CancellationToken cancellationToken = default);

    Task SavePresenceAsync(
        NebulaPresenceState state,
        CancellationToken cancellationToken = default,
        string source = "operator");

    Task<IReadOnlyList<NebulaStateAuditEvent>> GetRecentAuditAsync(
        int limit = 100,
        CancellationToken cancellationToken = default);

    Task DeleteIdentityAndPresenceAsync(
        CancellationToken cancellationToken = default,
        string source = "operator");
}

public enum NebulaLifeEventKind
{
    IdentityUpdated,
    PresenceChanged,
    OperatorDataErased,
    ObjectiveCreated
}

public sealed record NebulaStateAuditEvent(
    Guid Id,
    NebulaLifeEventKind Kind,
    DateTimeOffset OccurredAt,
    string Source,
    string? ContextId);

public enum NebulaObjectiveOrigin
{
    UserDelegated,
    SystemSuggestion
}

public enum NebulaObjectiveStatus
{
    Proposed,
    Ready,
    Running,
    Paused,
    Blocked,
    Completed,
    Failed,
    NeedsReview,
    Cancelled
}

public sealed record NebulaObjective(
    Guid Id,
    string Title,
    NebulaObjectiveOrigin Origin,
    NebulaObjectiveStatus Status,
    string SuccessCriteria,
    DateTimeOffset CreatedAt,
    DateTimeOffset? DueAt = null,
    int Priority = 50,
    IReadOnlyList<Guid>? DependsOn = null,
    int EstimatedCost = 0,
    string? WorkspaceRoot = null,
    Guid? ConversationId = null,
    NebulaInitiativeLevel InitiativeLevel = NebulaInitiativeLevel.SuggestOnly,
    string RiskClass = "local",
    int MaxAttempts = 3,
    int AttemptCount = 0,
    Guid? LastRunId = null,
    DateTimeOffset? ApprovedAt = null,
    string? ApprovedBy = null,
    Guid Version = default,
    string UserId = "")
{
    public bool IsUserDelegated => Origin == NebulaObjectiveOrigin.UserDelegated;

    public bool IsTerminal => Status is
        NebulaObjectiveStatus.Completed
        or NebulaObjectiveStatus.Failed
        or NebulaObjectiveStatus.Cancelled;

    public bool IsRunnable => Status == NebulaObjectiveStatus.Ready;

    public IReadOnlyList<Guid> Dependencies => DependsOn ?? [];

    public int GetSchedulingPriority(DateTimeOffset now)
    {
        var waiting = now - CreatedAt;
        if (waiting < TimeSpan.Zero)
        {
            waiting = TimeSpan.Zero;
        }

        var aging = (int)Math.Min(120, Math.Floor(waiting.TotalHours * 2));
        return Priority + aging;
    }

    public bool IsValid(out string error)
    {
        if (!Enum.IsDefined(Origin) || !Enum.IsDefined(Status) || !Enum.IsDefined(InitiativeLevel))
        {
            error = "Objective origin, status, or initiative level is unknown.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(Title)
            || Title.Length > 256
            || string.IsNullOrWhiteSpace(SuccessCriteria)
            || SuccessCriteria.Length > 2000)
        {
            error = "Objectives require a title and success criteria within the supported limits.";
            return false;
        }

        if (DueAt is { } dueAt && dueAt < CreatedAt)
        {
            error = "An objective due date cannot precede its creation date.";
            return false;
        }

        if (Priority is < 0 or > 100)
        {
            error = "Objective priority must be between 0 and 100.";
            return false;
        }

        if (EstimatedCost < 0 || MaxAttempts < 1 || AttemptCount < 0)
        {
            error = "Objective cost and attempt counters must be positive and consistent.";
            return false;
        }

        if (RiskClass is { Length: > 64 } || WorkspaceRoot is { Length: > 2048 }
            || UserId is { Length: > 128 })
        {
            error = "Objective risk class, workspace, or user id exceeds the supported length.";
            return false;
        }

        if (DependsOn is not null && DependsOn.Any(dependency => dependency == Guid.Empty || dependency == Id))
        {
            error = "Objective dependencies must be non-empty and cannot reference the objective itself.";
            return false;
        }

        if (Origin == NebulaObjectiveOrigin.SystemSuggestion
            && Status == NebulaObjectiveStatus.Ready
            && ApprovedAt is null)
        {
            error = "A system suggestion cannot become ready without explicit operator approval.";
            return false;
        }

        if (Origin == NebulaObjectiveOrigin.SystemSuggestion
            && ApprovedAt is null
            && Status is not NebulaObjectiveStatus.Proposed
                and not NebulaObjectiveStatus.Ready
                and not NebulaObjectiveStatus.Cancelled)
        {
            error = "A system suggestion must remain proposed until the user delegates it.";
            return false;
        }

        error = string.Empty;
        return true;
    }
}

public sealed record NebulaConsent(
    Guid Id,
    string Subject,
    string Purpose,
    string Scope,
    string GrantedBy,
    DateTimeOffset GrantedAt,
    DateTimeOffset? ExpiresAt,
    DateTimeOffset? RevokedAt)
{
    public bool IsActiveAt(DateTimeOffset instant) =>
        RevokedAt is null
        && GrantedAt <= instant
        && (ExpiresAt is null || ExpiresAt > instant);

    public bool IsValid(out string error)
    {
        if (string.IsNullOrWhiteSpace(Subject)
            || string.IsNullOrWhiteSpace(Purpose)
            || string.IsNullOrWhiteSpace(Scope)
            || string.IsNullOrWhiteSpace(GrantedBy))
        {
            error = "Consent requires a subject, purpose, scope, and grantor.";
            return false;
        }

        if ((ExpiresAt is { } expiresAt && expiresAt <= GrantedAt)
            || (RevokedAt is { } revokedAt && revokedAt < GrantedAt))
        {
            error = "Consent expiry or revocation cannot precede its grant.";
            return false;
        }

        error = string.Empty;
        return true;
    }
}

/// <summary>
/// Episodic memory is separate from stable identity, learned preferences, and momentary
/// presence. Consolidation and contextual retrieval are separate follow-up capabilities.
/// </summary>
public sealed record NebulaAutobiographicalEpisode(
    Guid Id,
    string UserId,
    Guid ConversationId,
    Guid RunId,
    DateTimeOffset OccurredAt,
    string Workspace,
    string Objective,
    string Action,
    string Observation,
    string Outcome,
    IReadOnlyList<string> Participants,
    IReadOnlyList<string> Evidence,
    double Confidence,
    string Provenance,
    DateTimeOffset? ExpiresAt)
{
    public bool IsValid(out string error)
    {
        if (Id == Guid.Empty || RunId == Guid.Empty || ConversationId == Guid.Empty
            || string.IsNullOrWhiteSpace(UserId) || UserId.Length > 128
            || string.IsNullOrWhiteSpace(Workspace) || Workspace.Length > 2048)
        {
            error = "An episode requires bounded user, conversation, run, and workspace identifiers.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(Objective) || Objective.Length > 2000
            || string.IsNullOrWhiteSpace(Action) || Action.Length > 4000
            || string.IsNullOrWhiteSpace(Observation) || Observation.Length > 4000
            || string.IsNullOrWhiteSpace(Outcome) || Outcome.Length > 2000
            || string.IsNullOrWhiteSpace(Provenance) || Provenance.Length > 256)
        {
            error = "Episode content and provenance are required and must fit their size limits.";
            return false;
        }

        if (Participants is null || Participants.Count is 0 or > 20
            || Participants.Any(value => string.IsNullOrWhiteSpace(value) || value.Length > 128)
            || Evidence is null || Evidence.Count > 100
            || Evidence.Any(value => string.IsNullOrWhiteSpace(value) || value.Length > 512))
        {
            error = "Episode participants or evidence are invalid or exceed their limits.";
            return false;
        }

        if (double.IsNaN(Confidence) || double.IsInfinity(Confidence) || Confidence is < 0 or > 1
            || (ExpiresAt is { } expiresAt && expiresAt <= OccurredAt))
        {
            error = "Episode confidence must be between 0 and 1 and expiry must follow occurrence.";
            return false;
        }

        error = string.Empty;
        return true;
    }
}

public interface INebulaEpisodeStore
{
    Task<NebulaAutobiographicalEpisode?> GetAsync(
        string userId,
        Guid episodeId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NebulaAutobiographicalEpisode>> GetRecentAsync(
        string userId,
        Guid? conversationId = null,
        string? workspace = null,
        int limit = 50,
        CancellationToken cancellationToken = default);

    Task<NebulaAutobiographicalEpisode> SaveIfAbsentAsync(
        NebulaAutobiographicalEpisode episode,
        CancellationToken cancellationToken = default);

    Task<NebulaAutobiographicalEpisode?> UpdateAsync(
        NebulaAutobiographicalEpisode episode,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(string userId, Guid episodeId, CancellationToken cancellationToken = default);

    Task<int> DeleteExpiredAsync(
        DateTimeOffset now,
        CancellationToken cancellationToken = default);

    Task<int> DeleteAllAsync(string userId, CancellationToken cancellationToken = default);
}

/// <summary>Display-only snapshot of a derived memory invalidated by an episode correction.</summary>
public sealed record NebulaInvalidatedMemory(
    string Kind,
    Guid Id,
    string Summary)
{
    public bool IsValid(out string error)
    {
        if (string.IsNullOrWhiteSpace(Kind) || Kind.Length > 32
            || Id == Guid.Empty
            || string.IsNullOrWhiteSpace(Summary) || Summary.Length > 1000)
        {
            error = "Invalidated memory snapshots require a kind, an id, and a bounded summary.";
            return false;
        }

        error = string.Empty;
        return true;
    }
}

/// <summary>Audit trail entry created whenever an operator corrects an episode.</summary>
public sealed record NebulaEpisodeCorrection(
    Guid Id,
    string UserId,
    Guid EpisodeId,
    int Version,
    string PreviousAction,
    string PreviousOutcome,
    string PreviousProvenance,
    string CorrectedAction,
    string CorrectedOutcome,
    string CorrectedProvenance,
    DateTimeOffset CorrectedAt,
    string Source,
    IReadOnlyList<NebulaInvalidatedMemory>? InvalidatedMemories = null)
{
    public bool IsValid(out string error)
    {
        if (Id == Guid.Empty || EpisodeId == Guid.Empty
            || string.IsNullOrWhiteSpace(UserId) || UserId.Length > 128
            || Version < 1
            || string.IsNullOrWhiteSpace(PreviousAction) || PreviousAction.Length > 4000
            || string.IsNullOrWhiteSpace(PreviousOutcome) || PreviousOutcome.Length > 2000
            || string.IsNullOrWhiteSpace(PreviousProvenance) || PreviousProvenance.Length > 256
            || string.IsNullOrWhiteSpace(CorrectedAction) || CorrectedAction.Length > 4000
            || string.IsNullOrWhiteSpace(CorrectedOutcome) || CorrectedOutcome.Length > 2000
            || string.IsNullOrWhiteSpace(CorrectedProvenance) || CorrectedProvenance.Length > 256
            || string.IsNullOrWhiteSpace(Source) || Source.Length > 128)
        {
            error = "Episode corrections require bounded previous and corrected values.";
            return false;
        }

        if (InvalidatedMemories is { Count: > 100 }
            || (InvalidatedMemories is not null && InvalidatedMemories.Any(memory => memory is null || !memory.IsValid(out _))))
        {
            error = "Episode correction invalidated-memory snapshots are invalid or exceed their limit.";
            return false;
        }

        error = string.Empty;
        return true;
    }
}

public interface INebulaEpisodeCorrectionStore
{
    Task<NebulaEpisodeCorrection> AddAsync(
        NebulaEpisodeCorrection correction,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NebulaEpisodeCorrection>> GetForEpisodeAsync(
        string userId,
        Guid episodeId,
        int limit = 50,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NebulaEpisodeCorrection>> GetForUserAsync(
        string userId,
        int limit = 500,
        CancellationToken cancellationToken = default);

    Task<int> DeleteByEpisodeAsync(
        string userId,
        Guid episodeId,
        CancellationToken cancellationToken = default);

    Task<int> DeleteAllAsync(string userId, CancellationToken cancellationToken = default);
}

public enum NebulaSemanticMemoryStatus
{
    Proposed,
    Confirmed,
    Rejected,
    NeedsRevalidation,
    Conflicted
}

/// <summary>Distinguishes a directly observed claim from one derived by consolidation or inference.</summary>
public enum NebulaSemanticMemoryKind
{
    Observed,
    Synthesized,
    Inferred,
    Hypothesis
}

/// <summary>Marks memories that must never be recalled automatically (credentials, personal data).</summary>
public enum NebulaMemorySensitivity
{
    Normal,
    Sensitive
}

/// <summary>A source-linked semantic claim. Only recently validated Confirmed facts are recallable.</summary>
public sealed record NebulaSemanticMemoryFact(
    Guid Id,
    string UserId,
    string Scope,
    string Key,
    string Statement,
    Guid SourceEpisodeId,
    string Provenance,
    double Confidence,
    NebulaSemanticMemoryStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastValidatedAt,
    NebulaSemanticMemoryKind Kind = NebulaSemanticMemoryKind.Observed,
    NebulaMemorySensitivity Sensitivity = NebulaMemorySensitivity.Normal,
    IReadOnlyList<Guid>? SourceEpisodeIds = null)
{
    public NebulaClaimKind EpistemicKind => Status switch
    {
        NebulaSemanticMemoryStatus.Confirmed => NebulaClaimKind.ConfirmedFact,
        _ => Kind switch
        {
            NebulaSemanticMemoryKind.Synthesized or NebulaSemanticMemoryKind.Inferred =>
                NebulaClaimKind.Inference,
            NebulaSemanticMemoryKind.Hypothesis => NebulaClaimKind.Hypothesis,
            _ => NebulaClaimKind.Observation
        }
    };

    /// <summary>Full provenance, always containing at least the representative source episode.</summary>
    public IReadOnlyList<Guid> EffectiveSourceEpisodeIds =>
        SourceEpisodeIds is { Count: > 0 } ids ? ids : [SourceEpisodeId];

    public bool IsValid(out string error)
    {
        var sourceIds = EffectiveSourceEpisodeIds;
        if (Id == Guid.Empty || SourceEpisodeId == Guid.Empty
            || string.IsNullOrWhiteSpace(UserId) || UserId.Length > 128
            || string.IsNullOrWhiteSpace(Scope) || Scope.Length > 2048
            || string.IsNullOrWhiteSpace(Key) || Key.Length > 128
            || string.IsNullOrWhiteSpace(Statement) || Statement.Length > 2000
            || string.IsNullOrWhiteSpace(Provenance) || Provenance.Length > 256
            || !Enum.IsDefined(Status) || !Enum.IsDefined(Kind) || !Enum.IsDefined(Sensitivity)
            || double.IsNaN(Confidence) || double.IsInfinity(Confidence) || Confidence is < 0 or > 1)
        {
            error = "Semantic memory fields are invalid or exceed their limits.";
            return false;
        }

        if (sourceIds.Count is 0 or > 100 || sourceIds.Any(id => id == Guid.Empty)
            || !sourceIds.Contains(SourceEpisodeId))
        {
            error = "Semantic memory source episodes are invalid or missing the representative episode.";
            return false;
        }

        if (Status == NebulaSemanticMemoryStatus.Confirmed && LastValidatedAt is null)
        {
            error = "A confirmed semantic fact requires a validation timestamp.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    public bool IsAvailableForRecall(DateTimeOffset now, TimeSpan? maxAge = null) =>
        Status == NebulaSemanticMemoryStatus.Confirmed
        && Sensitivity != NebulaMemorySensitivity.Sensitive
        && LastValidatedAt is { } validatedAt
        && validatedAt <= now
        && now - validatedAt <= (maxAge ?? TimeSpan.FromDays(90));
}

public interface INebulaSemanticMemoryStore
{
    Task<NebulaSemanticMemoryFact?> GetAsync(
        string userId,
        Guid factId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NebulaSemanticMemoryFact>> GetRecentAsync(
        string userId,
        NebulaSemanticMemoryStatus? status = null,
        string? scope = null,
        int limit = 100,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NebulaSemanticMemoryFact>> GetBySourceEpisodeAsync(
        string userId,
        Guid episodeId,
        CancellationToken cancellationToken = default);

    Task<NebulaSemanticMemoryFact> SaveProposalIfAbsentAsync(
        NebulaSemanticMemoryFact fact,
        CancellationToken cancellationToken = default);

    Task<NebulaSemanticMemoryFact?> SetStatusAsync(
        string userId,
        Guid factId,
        NebulaSemanticMemoryStatus status,
        DateTimeOffset? validatedAt = null,
        CancellationToken cancellationToken = default);

    Task<int> DeleteAllAsync(string userId, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(string userId, Guid factId, CancellationToken cancellationToken = default);

    Task<int> DeleteBySourceEpisodeAsync(string userId, Guid episodeId, CancellationToken cancellationToken = default);
}

public enum NebulaProceduralMemoryStatus
{
    Proposed,
    Confirmed,
    Rejected,
    NeedsRevalidation
}

public enum NebulaProcedureRisk
{
    Unassessed,
    Low,
    Medium,
    High,
    Critical
}

/// <summary>A source-linked, operator-reviewed playbook. Recalled procedures are guidance, never executable authorization.</summary>
public sealed record NebulaProceduralMemory(
    Guid Id,
    string UserId,
    string Workspace,
    string Key,
    string Name,
    IReadOnlyList<string> Preconditions,
    IReadOnlyList<string> Steps,
    NebulaProcedureRisk Risk,
    IReadOnlyList<string> RiskNotes,
    int Version,
    IReadOnlyList<Guid> SourceEpisodeIds,
    IReadOnlyList<string> Evidence,
    double Confidence,
    NebulaProceduralMemoryStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastValidatedAt,
    NebulaMemorySensitivity Sensitivity = NebulaMemorySensitivity.Normal)
{
    public bool IsValid(out string error)
    {
        if (Id == Guid.Empty || string.IsNullOrWhiteSpace(UserId) || UserId.Length > 128
            || string.IsNullOrWhiteSpace(Workspace) || Workspace.Length > 2048
            || string.IsNullOrWhiteSpace(Key) || Key.Length > 128
            || string.IsNullOrWhiteSpace(Name) || Name.Length > 256
            || !Enum.IsDefined(Risk) || !Enum.IsDefined(Status) || !Enum.IsDefined(Sensitivity)
            || Version < 1
            || double.IsNaN(Confidence) || double.IsInfinity(Confidence) || Confidence is < 0 or > 1)
        {
            error = "Procedural memory fields are invalid or exceed their limits.";
            return false;
        }

        if (Preconditions is null or { Count: 0 } || !ValidList(Preconditions, 20, 512)
            || Steps is null or { Count: 0 } || !ValidList(Steps, 20, 1000)
            || RiskNotes is null or { Count: 0 } || !ValidList(RiskNotes, 20, 512)
            || SourceEpisodeIds is null
            || SourceEpisodeIds.Count is 0 or > 100 || SourceEpisodeIds.Any(id => id == Guid.Empty)
            || Evidence is null or { Count: 0 } || !ValidList(Evidence, 100, 512))
        {
            error = "Procedural memory preconditions, steps, risks, sources, or evidence are invalid.";
            return false;
        }

        if (Status == NebulaProceduralMemoryStatus.Confirmed && LastValidatedAt is null)
        {
            error = "A confirmed procedure requires a validation timestamp.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    public bool IsAvailableForRecall(DateTimeOffset now, TimeSpan? maxAge = null) =>
        Status == NebulaProceduralMemoryStatus.Confirmed
        && Sensitivity != NebulaMemorySensitivity.Sensitive
        && LastValidatedAt is { } validatedAt
        && validatedAt <= now
        && now - validatedAt <= (maxAge ?? TimeSpan.FromDays(90));

    private static bool ValidList(IReadOnlyList<string>? values, int maxCount, int maxLength) =>
        values is not null && values.Count <= maxCount
        && values.All(value => !string.IsNullOrWhiteSpace(value) && value.Length <= maxLength);
}

public interface INebulaProceduralMemoryStore
{
    Task<NebulaProceduralMemory?> GetAsync(
        string userId,
        Guid procedureId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NebulaProceduralMemory>> GetRecentAsync(
        string userId,
        string? workspace = null,
        NebulaProceduralMemoryStatus? status = null,
        int limit = 100,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NebulaProceduralMemory>> GetBySourceEpisodeAsync(
        string userId,
        Guid episodeId,
        CancellationToken cancellationToken = default);

    Task<NebulaProceduralMemory> SaveProposalIfAbsentAsync(
        NebulaProceduralMemory procedure,
        CancellationToken cancellationToken = default);

    Task<NebulaProceduralMemory?> SetStatusAsync(
        string userId,
        Guid procedureId,
        NebulaProceduralMemoryStatus status,
        DateTimeOffset? validatedAt = null,
        CancellationToken cancellationToken = default);

    Task<int> DeleteAllAsync(string userId, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(string userId, Guid procedureId, CancellationToken cancellationToken = default);

    Task<int> DeleteBySourceEpisodeAsync(string userId, Guid episodeId, CancellationToken cancellationToken = default);
}

public interface INebulaObjectiveStore
{
    Task<NebulaObjective?> GetAsync(Guid objectiveId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NebulaObjective>> GetRecentAsync(
        int limit = 50,
        CancellationToken cancellationToken = default);

    /// <summary>Uses the caller-generated Id as an idempotency key for retry safety.</summary>
    Task<NebulaObjective> CreateIfAbsentAsync(
        NebulaObjective objective,
        CancellationToken cancellationToken = default);

    Task<NebulaObjective?> UpdateAsync(
        NebulaObjective objective,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NebulaObjective>> GetByStatusAsync(
        NebulaObjectiveStatus status,
        int limit = 100,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NebulaObjective>> GetRunnableAsync(
        string userId,
        DateTimeOffset now,
        int limit = 100,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(Guid objectiveId, CancellationToken cancellationToken = default);
}
