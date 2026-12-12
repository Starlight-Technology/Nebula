using Nebula.Core.Learning;

namespace Nebula.Postgres.Context.Entities;

public sealed class NebulaFeedbackEntity
{
    public Guid Id { get; set; }

    public string UserId { get; set; } = string.Empty;

    public NebulaFeedbackTargetKind TargetKind { get; set; }

    public Guid TargetId { get; set; }

    public NebulaFeedbackAction Action { get; set; }

    public string? Comment { get; set; }

    public string? Correction { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string? AppliedEffect { get; set; }
}
