using Nebula.Core.Agent;
using Nebula.Core.Autonomy;
using Nebula.Core.Identity;
using Nebula.Core.Telemetry;
using Nebula.Llama.Client.Telemetry;

namespace Nebula.Autonomy;

public interface IAutonomySupervisor
{
    NebulaSupervisorVerdict EvaluatePre(
        NebulaObjective objective,
        NebulaAutonomySettings settings,
        DateTimeOffset now);

    NebulaSupervisorVerdict EvaluateResources(
        NebulaBudget budget,
        HostTelemetrySnapshot? telemetry);

    NebulaSupervisorVerdict EvaluatePost(
        NebulaObjective objective,
        NebulaAutonomyJob job,
        AgentRun? run,
        NebulaAutonomySettings settings);
}

public sealed class AutonomySupervisor : IAutonomySupervisor
{
    public NebulaSupervisorVerdict EvaluatePre(
        NebulaObjective objective,
        NebulaAutonomySettings settings,
        DateTimeOffset now)
    {
        if (objective.Origin == NebulaObjectiveOrigin.SystemSuggestion
            && objective.ApprovedAt is null)
        {
            return new NebulaSupervisorVerdict(
                NebulaSupervisorDecision.PauseForApproval,
                "A system suggestion requires explicit operator approval.");
        }

        if (objective.Status != NebulaObjectiveStatus.Ready)
        {
            return new NebulaSupervisorVerdict(
                NebulaSupervisorDecision.Retry,
                $"Objective status is {objective.Status}, not Ready.");
        }

        if (objective.UserId.Length > 0
            && !string.Equals(objective.UserId, settings.UserId, StringComparison.Ordinal))
        {
            return new NebulaSupervisorVerdict(
                NebulaSupervisorDecision.Fail,
                "Objective belongs to a different user.");
        }

        if (objective.DueAt is { } dueAt && dueAt > now)
        {
            return new NebulaSupervisorVerdict(
                NebulaSupervisorDecision.Retry,
                "Objective is not due yet.");
        }

        if (objective.InitiativeLevel > settings.InitiativeLevel)
        {
            return new NebulaSupervisorVerdict(
                NebulaSupervisorDecision.PauseForApproval,
                $"Objective requires initiative level {objective.InitiativeLevel}, but the workspace allows {settings.InitiativeLevel}.");
        }

        if (IsHighRisk(objective.RiskClass)
            && settings.InitiativeLevel != NebulaInitiativeLevel.LowRiskLocal)
        {
            return new NebulaSupervisorVerdict(
                NebulaSupervisorDecision.PauseForApproval,
                $"Objective risk class '{objective.RiskClass}' requires explicit low-risk autonomy.");
        }

        if (objective.AttemptCount >= objective.MaxAttempts)
        {
            return new NebulaSupervisorVerdict(
                NebulaSupervisorDecision.Fail,
                "Objective exhausted its maximum attempt count.");
        }

        return new NebulaSupervisorVerdict(
            NebulaSupervisorDecision.Approve,
            "Objective is ready and within the configured autonomy policy.");
    }

    public NebulaSupervisorVerdict EvaluateResources(
        NebulaBudget budget,
        HostTelemetrySnapshot? telemetry)
    {
        if (telemetry is null)
        {
            return new NebulaSupervisorVerdict(
                NebulaSupervisorDecision.Approve,
                "Host telemetry is unavailable; resource limits are enforced by the run budget.");
        }

        if (budget.MaxCpuPercent > 0
            && telemetry.Cpu.UsagePercent is { } cpu
            && cpu > budget.MaxCpuPercent)
        {
            return new NebulaSupervisorVerdict(
                NebulaSupervisorDecision.Retry,
                $"Host CPU usage {cpu:F1}% exceeds the autonomy budget of {budget.MaxCpuPercent:F1}%.");
        }

        if (budget.MaxMemoryMb > 0
            && telemetry.Memory.TotalBytes > 0)
        {
            var availableMb = telemetry.Memory.AvailableBytes / (1024d * 1024d);
            if (availableMb < budget.MaxMemoryMb)
            {
                return new NebulaSupervisorVerdict(
                    NebulaSupervisorDecision.Retry,
                    $"Host available memory {availableMb:F0} MB is below the autonomy budget of {budget.MaxMemoryMb} MB.");
            }
        }

        return new NebulaSupervisorVerdict(
            NebulaSupervisorDecision.Approve,
            "Host resources are within the autonomy budget.");
    }

    public NebulaSupervisorVerdict EvaluatePost(
        NebulaObjective objective,
        NebulaAutonomyJob job,
        AgentRun? run,
        NebulaAutonomySettings settings)
    {
        if (run is null)
        {
            return new NebulaSupervisorVerdict(
                NebulaSupervisorDecision.Retry,
                "The agent run record is not available.");
        }

        return run.Status switch
        {
            "Completed" when run.Steps.Count > 0 || run.Artifacts.Count > 0 =>
                new NebulaSupervisorVerdict(
                    NebulaSupervisorDecision.Approve,
                    "The run completed with recorded evidence."),
            "Completed" when objective.Origin == NebulaObjectiveOrigin.UserDelegated
                && !string.IsNullOrWhiteSpace(run.Response) =>
                new NebulaSupervisorVerdict(
                    NebulaSupervisorDecision.Approve,
                    "The run completed with a final response for a user-delegated objective."),
            "Completed" =>
                new NebulaSupervisorVerdict(
                    NebulaSupervisorDecision.Retry,
                    "The run completed without evidence or a final response."),
            "AwaitingApproval" =>
                new NebulaSupervisorVerdict(
                    NebulaSupervisorDecision.PauseForApproval,
                    "The run is waiting for operator approval."),
            "Cancelled" =>
                new NebulaSupervisorVerdict(
                    NebulaSupervisorDecision.Fail,
                    "The run was cancelled."),
            "Blocked" or "Unsafe" =>
                new NebulaSupervisorVerdict(
                    NebulaSupervisorDecision.Fail,
                    $"The run ended with safety status {run.Status}."),
            _ when job.Attempt + 1 >= settings.MaxAttempts =>
                new NebulaSupervisorVerdict(
                    NebulaSupervisorDecision.Fail,
                    $"The run ended with status {run.Status} after the maximum attempts."),
            _ =>
                new NebulaSupervisorVerdict(
                    NebulaSupervisorDecision.Retry,
                    $"The run ended with status {run.Status}; a retry is allowed.")
        };
    }

    public static bool IsHighRisk(string? riskClass) =>
        riskClass is not null
        && (riskClass.Contains("high", StringComparison.OrdinalIgnoreCase)
            || riskClass.Contains("critical", StringComparison.OrdinalIgnoreCase)
            || riskClass.Contains("network", StringComparison.OrdinalIgnoreCase)
            || riskClass.Contains("install", StringComparison.OrdinalIgnoreCase)
            || riskClass.Contains("privileged", StringComparison.OrdinalIgnoreCase)
            || riskClass.Contains("destructive", StringComparison.OrdinalIgnoreCase));
}
