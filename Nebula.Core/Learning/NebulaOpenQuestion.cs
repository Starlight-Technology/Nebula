namespace Nebula.Core.Learning;

public enum NebulaOpenQuestionOrigin
{
    Operator = 0,
    SystemSuggestion = 1
}

public enum NebulaOpenQuestionStatus
{
    Open = 0,
    Researching = 1,
    Answered = 2,
    Abandoned = 3
}

/// <summary>
/// A question the Nebula may want to investigate. Curiosity is metadata only:
/// it never authorizes execution, network access, or changes to preferences.
/// </summary>
public sealed record NebulaOpenQuestion
{
    public const int MaxQuestionLength = 1000;
    public const int MaxMotivationLength = 2000;
    public const int MaxClosingCriterionLength = 2000;
    public const int MaxAnswerSummaryLength = 4000;
    public const int MaxWorkspaceLength = 2048;
    public const int MaxUserIdLength = 128;
    public const int MaxAuthorizedByLength = 128;

    public Guid Id { get; init; } = Guid.NewGuid();

    public string UserId { get; init; } = string.Empty;

    public string Workspace { get; init; } = string.Empty;

    public string Question { get; init; } = string.Empty;

    public string Motivation { get; init; } = string.Empty;

    public string ClosingCriterion { get; init; } = string.Empty;

    public NebulaOpenQuestionOrigin Origin { get; init; }

    public NebulaOpenQuestionStatus Status { get; init; }

    public int Priority { get; init; } = 50;

    public int EstimatedCost { get; init; }

    public Guid? RelatedObjectiveId { get; init; }

    public bool ResearchAuthorized { get; init; }

    public DateTimeOffset? AuthorizedAt { get; init; }

    public string? AuthorizedBy { get; init; }

    public string? AnswerSummary { get; init; }

    public string QuestionHash { get; init; } = string.Empty;

    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedAt { get; init; } = DateTimeOffset.UtcNow;

    public DateTimeOffset? ClosedAt { get; init; }

    public Guid Version { get; init; }

    public bool IsValid(out string? error)
    {
        if (string.IsNullOrWhiteSpace(UserId) || UserId.Length > MaxUserIdLength)
        {
            error = $"UserId is required and must be at most {MaxUserIdLength} characters.";
            return false;
        }

        if (Workspace.Length > MaxWorkspaceLength)
        {
            error = $"Workspace must be at most {MaxWorkspaceLength} characters.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(Question) || Question.Length > MaxQuestionLength)
        {
            error = $"Question is required and must be at most {MaxQuestionLength} characters.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(Motivation) || Motivation.Length > MaxMotivationLength)
        {
            error = $"Motivation is required and must be at most {MaxMotivationLength} characters.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(ClosingCriterion)
            || ClosingCriterion.Length > MaxClosingCriterionLength)
        {
            error = $"ClosingCriterion is required and must be at most {MaxClosingCriterionLength} characters.";
            return false;
        }

        if (!Enum.IsDefined(Origin) || !Enum.IsDefined(Status))
        {
            error = "Origin or status is invalid.";
            return false;
        }

        if (Priority is < 0 or > 100)
        {
            error = "Priority must be between 0 and 100.";
            return false;
        }

        if (EstimatedCost < 0)
        {
            error = "EstimatedCost cannot be negative.";
            return false;
        }

        if (Status == NebulaOpenQuestionStatus.Answered
            && string.IsNullOrWhiteSpace(AnswerSummary))
        {
            error = "An answered question requires an answer summary.";
            return false;
        }

        if (AnswerSummary is { Length: > MaxAnswerSummaryLength })
        {
            error = $"AnswerSummary must be at most {MaxAnswerSummaryLength} characters.";
            return false;
        }

        if (AuthorizedBy is { Length: > MaxAuthorizedByLength })
        {
            error = $"AuthorizedBy must be at most {MaxAuthorizedByLength} characters.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(QuestionHash))
        {
            error = "QuestionHash is required.";
            return false;
        }

        error = null;
        return true;
    }
}
