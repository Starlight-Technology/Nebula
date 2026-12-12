using Nebula.Core.Projects;

namespace Nebula.Core.Agent;

public enum NebulaSelfImprovementStatus
{
    Proposed = 0,
    BranchCreated = 1,
    TestsPassed = 2,
    TestsFailed = 3,
    AwaitingReview = 4,
    Rejected = 5
}

public sealed record NebulaSelfImprovementRequest(
    string WorkspaceRoot,
    string Title,
    string Rationale,
    IReadOnlyList<PlannedPatchFile> Files,
    TestFramework Framework = TestFramework.Unknown,
    string? BranchName = null,
    bool RunTests = true,
    bool DryRun = true);

public sealed record NebulaSelfImprovementResult(
    bool Success,
    NebulaSelfImprovementStatus Status,
    string? BranchName,
    string? PreviousBranch,
    IReadOnlyList<string> ChangedFiles,
    TestRunResult? TestResult,
    IReadOnlyList<string> Warnings,
    string? Error);

public interface INebulaSelfImprovementService
{
    Task<NebulaSelfImprovementResult> ProposeAsync(
        NebulaSelfImprovementRequest request,
        CancellationToken cancellationToken = default);
}
