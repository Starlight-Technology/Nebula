using Nebula.Core.Agent;
using Nebula.Core.Projects;

namespace Nebula.Agent.Application;

public sealed class NebulaSelfImprovementService(
    IGitService git,
    IPlannedPatchApplier patches,
    ITestRunnerService tests) : INebulaSelfImprovementService
{
    public async Task<NebulaSelfImprovementResult> ProposeAsync(
        NebulaSelfImprovementRequest request,
        CancellationToken cancellationToken = default)
    {
        var warnings = new List<string>();
        if (string.IsNullOrWhiteSpace(request.WorkspaceRoot)
            || !Directory.Exists(request.WorkspaceRoot))
        {
            return Failed("Workspace root does not exist.");
        }

        if (request.Files.Count == 0)
        {
            return Failed("A self-improvement proposal requires at least one file.");
        }

        if (string.IsNullOrWhiteSpace(request.Title)
            || string.IsNullOrWhiteSpace(request.Rationale))
        {
            return Failed("A self-improvement proposal requires a title and rationale.");
        }

        var branch = NormalizeBranch(request.BranchName ?? BuildBranchName(request.Title));
        if (branch is null)
        {
            return Failed("Invalid self-improvement branch name.");
        }

        var status = await git.GetStatusAsync(request.WorkspaceRoot, cancellationToken);
        if (!status.IsRepository)
        {
            return Failed(status.Error ?? "Workspace is not a git repository.");
        }

        if (status.HasUncommittedChanges)
        {
            warnings.Add(
                "O workspace tem alteracoes pendentes; a proposta nao deve ser promovida sem revisao.");
        }

        if (request.DryRun)
        {
            return new NebulaSelfImprovementResult(
                true,
                NebulaSelfImprovementStatus.Proposed,
                branch,
                status.CurrentBranch,
                request.Files.Select(file => file.RelativePath).ToList(),
                null,
                warnings,
                null);
        }

        var branchResult = await git.CreateBranchAsync(
            request.WorkspaceRoot,
            branch,
            checkout: true,
            cancellationToken);
        if (!branchResult.Success)
        {
            return new NebulaSelfImprovementResult(
                false,
                NebulaSelfImprovementStatus.Proposed,
                branch,
                status.CurrentBranch,
                [],
                null,
                warnings,
                branchResult.Error);
        }

        var patchResult = await patches.ApplyAsync(
            new PlannedPatchRequest(
                request.Rationale,
                request.Files,
                request.WorkspaceRoot,
                request.WorkspaceRoot),
            cancellationToken);
        if (!patchResult.Success)
        {
            return new NebulaSelfImprovementResult(
                false,
                NebulaSelfImprovementStatus.BranchCreated,
                branch,
                branchResult.PreviousBranch,
                patchResult.AppliedFiles,
                null,
                warnings,
                patchResult.Error);
        }

        TestRunResult? testResult = null;
        if (request.RunTests)
        {
            var framework = request.Framework;
            if (framework == TestFramework.Unknown)
            {
                framework = await tests.DetectFrameworkAsync(
                    request.WorkspaceRoot,
                    cancellationToken);
            }

            if (framework == TestFramework.Unknown)
            {
                warnings.Add(
                    "Framework de testes nao detectado; a proposta ficou aguardando revisao manual.");
            }
            else
            {
                testResult = await tests.RunAllTestsAsync(
                    request.WorkspaceRoot,
                    framework,
                    timeoutSeconds: 0,
                    cancellationToken);
            }
        }

        var finalStatus = testResult switch
        {
            null => NebulaSelfImprovementStatus.AwaitingReview,
            { Success: true } => NebulaSelfImprovementStatus.TestsPassed,
            _ => NebulaSelfImprovementStatus.TestsFailed
        };
        return new NebulaSelfImprovementResult(
            testResult?.Success ?? true,
            finalStatus,
            branch,
            branchResult.PreviousBranch,
            patchResult.AppliedFiles,
            testResult,
            warnings,
            testResult is { Success: false } ? testResult.Error : null);
    }

    private static NebulaSelfImprovementResult Failed(string error) =>
        new(false, NebulaSelfImprovementStatus.Proposed, null, null, [], null, [], error);

    private static string BuildBranchName(string title)
    {
        var name = new string(title
            .Trim()
            .ToLowerInvariant()
            .Select(character => char.IsLetterOrDigit(character) ? character : '-')
            .ToArray());
        while (name.Contains("--", StringComparison.Ordinal))
        {
            name = name.Replace("--", "-", StringComparison.Ordinal);
        }

        name = name.Trim('-');
        if (name.Length > 60)
        {
            name = name[..60].Trim('-');
        }

        return $"nebula/self-improvement/{name}";
    }

    private static string? NormalizeBranch(string branch)
    {
        var value = (branch ?? string.Empty).Trim();
        if (!value.StartsWith("nebula/self-improvement/", StringComparison.Ordinal)
            || value.Length is 0 or > 120
            || value.Contains("..", StringComparison.Ordinal)
            || value.Contains(' ', StringComparison.Ordinal)
            || value.Any(char.IsControl)
            || value.Any(character => !(char.IsLetterOrDigit(character)
                || character is '-' or '_' or '.' or '/')))
        {
            return null;
        }

        return value;
    }
}
