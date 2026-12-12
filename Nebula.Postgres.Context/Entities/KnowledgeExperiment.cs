using Nebula.Core.Learning;

namespace Nebula.Postgres.Context.Entities;

public sealed class KnowledgeExperiment
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid KnowledgeItemId { get; set; }

    public VerificationKind VerificationKind { get; set; }

    public string? Hypothesis { get; set; }

    public string? Variables { get; set; }

    public string? Environment { get; set; }

    public string? Procedure { get; set; }

    public string? Result { get; set; }

    public string? Reproducibility { get; set; }

    public string? Conclusion { get; set; }

    public bool Isolated { get; set; }

    public string? CommandExecuted { get; set; }

    public string? TestCode { get; set; }

    public int? ExitCode { get; set; }

    public string? StdOut { get; set; }

    public string? StdErr { get; set; }

    public bool Success { get; set; }

    public string? FailureReason { get; set; }

    public string? ErrorCategory { get; set; }

    public string? ResolvedCommand { get; set; }

    public string? EnvironmentFingerprint { get; set; }

    public int RetryCount { get; set; }

    public Guid? OriginalExperimentId { get; set; }

    public string EvidenceHash { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public KnowledgeItem? KnowledgeItem { get; set; }
}
