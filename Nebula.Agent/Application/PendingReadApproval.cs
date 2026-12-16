using Nebula.Core.Agent;
using Nebula.Core.Operations;
using Nebula.Core.Safety;

namespace Nebula.Agent.Application;

public sealed record PendingReadApproval(Guid ConversationId, CommandExecution Command)
{
    // This only reconstructs a confirmation prompt. The orchestrator must still
    // reserve the approval atomically and the executor must apply current policy.
    public static async Task<PendingReadApproval?> FindAsync(
        IAgentRunStore store, Guid runId, string? workspace, CancellationToken cancellationToken)
    {
        var run = await store.GetRunAsync(runId, cancellationToken);
        if (run is not { Status: "AwaitingApproval", IsCancelled: false } ||
            run.ConversationId == Guid.Empty ||
            (!string.IsNullOrWhiteSpace(workspace) &&
             !string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(workspace)),
                 Path.TrimEndingDirectorySeparator(run.WorkspaceRoot ?? ""), StringComparison.Ordinal)) ||
            await store.GetRunsByParentAsync(runId, cancellationToken) is not { Count: 0 })
            return null;

        var pending = run.Steps.Where(step => step.SafetyDecision == CommandSafetyDecisionType.AskApproval &&
            !step.Success && !step.ApprovedByUser && !step.AutoApproved).Take(2).ToArray();
        if (pending is not [{ OperationKind: OperationKind.FileRead, ExitCode: null,
                TargetPath: { } path, WorkingDirectory: { } directory } step] ||
            step.Id == Guid.Empty || step.RunId != runId ||
            !Path.IsPathFullyQualified(path) || !Path.IsPathFullyQualified(directory) ||
            path.Any(char.IsControl) || directory.Any(char.IsControl) ||
            step.Command != $"read-file \"{path}\"")
            return null;

        return new PendingReadApproval(run.ConversationId, new CommandExecution
        {
            StepId = step.Id,
            OperationKind = OperationKind.FileRead,
            Objective = step.Objective,
            Run = step.Command,
            TargetPath = path,
            WorkingDirectory = directory,
            SafetyDecision = CommandSafetyDecisionType.AskApproval
        });
    }
}
