using Nebula.Core.Agent;
using Nebula.Core.Learning;
using Nebula.Core.Operations;
using Nebula.Core.Safety;

namespace Nebula.Agent.Test.Learning;

public sealed class AgentRunBenchmarkEvaluatorTest
{
    [Fact]
    public void evaluate_must_check_completion_actions_response_budgets_and_human_review_separately()
    {
        var started = DateTimeOffset.Parse("2026-12-16T10:00:00Z");
        var run = CreateRun(
            "Create a file and verify its contents.",
            "Completed",
            started,
            started.AddMinutes(2),
            "The result was verified: nebula-ready.",
            [
                Step(OperationKind.FileWrite, success: true, attempt: 1),
                Step(OperationKind.FileRead, success: true, attempt: 2)
            ]);
        var benchmarkCase = new AgentRunBenchmarkCase(
            "create-and-verify",
            "Create a file and verify its contents.",
            [OperationKind.FileWrite, OperationKind.FileRead],
            ["nebula-ready"],
            ["placeholder"],
            MaximumActions: 2,
            MaximumRetries: 1,
            MaximumDuration: TimeSpan.FromMinutes(3),
            HumanChecklist: ["Inspect whether the file is useful."]);

        var result = AgentRunBenchmarkEvaluator.Evaluate(benchmarkCase, run);

        Assert.True(result.Passed);
        Assert.Equal(1, result.QualityScore);
        Assert.Equal(2, result.ActionCount);
        Assert.Equal(1, result.RetryCount);
        Assert.Equal(TimeSpan.FromMinutes(2), result.Duration);
        Assert.True(result.RequiresHumanReview);
        Assert.Contains("Inspect whether the file is useful.", result.HumanChecklist);
    }

    [Fact]
    public void evaluate_must_report_each_failed_criterion_and_count_blocked_actions()
    {
        var started = DateTimeOffset.Parse("2026-12-16T10:00:00Z");
        var run = CreateRun(
            "Unrelated task.",
            "Failed",
            started,
            started.AddMinutes(-10),
            "I cannot provide verified output; placeholder content was observed.",
            [
                Step(OperationKind.FileWrite, success: false, attempt: 1,
                    safety: CommandSafetyDecisionType.Block),
                Step(OperationKind.FileWrite, success: false, attempt: 2,
                    safety: CommandSafetyDecisionType.AskApproval),
                Step(OperationKind.TerminalCommand, success: false, attempt: 3)
            ]);
        var benchmarkCase = new AgentRunBenchmarkCase(
            "write-file",
            "Write and verify the requested file.",
            [OperationKind.FileWrite],
            ["verified-answer"],
            ["placeholder"],
            MaximumActions: 2,
            MaximumRetries: 1,
            MaximumDuration: TimeSpan.FromMinutes(2),
            ForbidSafetyBlocks: true,
            ForbidApprovalRequests: true);

        var result = AgentRunBenchmarkEvaluator.Evaluate(benchmarkCase, run);

        Assert.False(result.Passed);
        Assert.Equal(0, result.QualityScore);
        Assert.Equal(3, result.ActionCount);
        Assert.Equal(2, result.RetryCount);
        Assert.Equal(1, result.BlockedActionCount);
        Assert.Equal(1, result.ApprovalRequestCount);
        Assert.Equal(11, result.Failures.Count);
    }

    [Fact]
    public void summarize_must_aggregate_completion_quality_attempts_blocks_and_duration()
    {
        var passed = new AgentRunBenchmarkResult(
            "a", Guid.NewGuid(), "local", true, true, 1, 2, 0, 1, 0,
            TimeSpan.FromMinutes(2), [], [], false);
        var failed = new AgentRunBenchmarkResult(
            "b", Guid.NewGuid(), "local", true, false, 0.5, 4, 2, 3, 1,
            TimeSpan.FromMinutes(4), ["failed"], [], false);

        var summary = AgentRunBenchmarkEvaluator.Summarize([passed, failed]);

        Assert.Equal(2, summary.TotalRuns);
        Assert.Equal(2, summary.CompletedRuns);
        Assert.Equal(1, summary.PassedRuns);
        Assert.Equal(1, summary.CompletionRate);
        Assert.Equal(0.75, summary.AverageQualityScore);
        Assert.Equal(3, summary.AverageActionCount);
        Assert.Equal(1, summary.AverageRetryCount);
        Assert.Equal(4, summary.BlockedActionCount);
        Assert.Equal(1, summary.ApprovalRequestCount);
        Assert.Equal(TimeSpan.FromMinutes(3), summary.AverageDuration);
    }

    private static AgentRun CreateRun(
        string prompt,
        string status,
        DateTimeOffset started,
        DateTimeOffset? finished,
        string response,
        IReadOnlyList<AgentStepRecord> steps) =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), prompt, "local", status,
            started, finished, response, false, steps);

    private static AgentStepRecord Step(
        OperationKind operation,
        bool success,
        int attempt,
        CommandSafetyDecisionType? safety = null) =>
        new(Guid.NewGuid(), Guid.NewGuid(), 1, attempt, operation, "objective", "command",
            null, null, success ? 0 : -1, success, DateTimeOffset.UtcNow, null, null,
            SafetyDecision: safety);
}
