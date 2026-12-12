namespace Nebula.Core.Learning;

public enum NebulaFeedbackTargetKind
{
    AgentResponse = 0,
    KnowledgeItem = 1,
    SemanticMemory = 2,
    ProceduralMemory = 3
}

public enum NebulaFeedbackAction
{
    MarkUseful = 0,
    MarkNotUseful = 1,
    Approve = 2,
    Reject = 3,
    Correct = 4
}

public sealed record NebulaFeedbackEntry(
    Guid Id,
    string UserId,
    NebulaFeedbackTargetKind TargetKind,
    Guid TargetId,
    NebulaFeedbackAction Action,
    string? Comment,
    string? Correction,
    DateTimeOffset CreatedAt,
    string? AppliedEffect = null)
{
    public bool IsValid(out string error)
    {
        if (Id == Guid.Empty || TargetId == Guid.Empty
            || string.IsNullOrWhiteSpace(UserId) || UserId.Length > 128
            || !Enum.IsDefined(TargetKind) || !Enum.IsDefined(Action)
            || Comment is { Length: > 1000 }
            || Correction is { Length: > 4000 })
        {
            error = "Feedback entries require a user, target, action and bounded text.";
            return false;
        }

        if (Action == NebulaFeedbackAction.Correct
            && string.IsNullOrWhiteSpace(Correction))
        {
            error = "A correction requires the corrected text.";
            return false;
        }

        error = string.Empty;
        return true;
    }
}

public sealed record NebulaFeedbackResult(
    bool Success,
    string Message,
    NebulaFeedbackEntry? Entry);

public interface INebulaFeedbackStore
{
    Task AddAsync(
        NebulaFeedbackEntry entry,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NebulaFeedbackEntry>> GetRecentAsync(
        string userId,
        int limit = 100,
        CancellationToken cancellationToken = default);

    Task<int> DeleteAllAsync(
        string userId,
        CancellationToken cancellationToken = default);
}

public interface INebulaFeedbackService
{
    Task<NebulaFeedbackResult> RecordAsync(
        string userId,
        NebulaFeedbackTargetKind targetKind,
        Guid targetId,
        NebulaFeedbackAction action,
        string? comment = null,
        string? correction = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NebulaFeedbackEntry>> GetRecentAsync(
        string userId,
        int limit = 100,
        CancellationToken cancellationToken = default);
}
