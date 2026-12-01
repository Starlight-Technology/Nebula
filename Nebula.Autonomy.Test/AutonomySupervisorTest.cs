using Nebula.Autonomy;
using Nebula.Core.Agent;
using Nebula.Core.Autonomy;
using Nebula.Core.Configuration;
using Nebula.Core.Identity;
using Nebula.Core.Interactions;
using Nebula.Core.Operations;

namespace Nebula.Autonomy.Test;

public sealed class AutonomySupervisorTest
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void User_delegated_ready_objective_is_approved()
    {
        var verdict = new AutonomySupervisor().EvaluatePre(
            CreateObjective(NebulaObjectiveOrigin.UserDelegated, NebulaObjectiveStatus.Ready),
            CreateSettings(),
            Now);

        Assert.Equal(NebulaSupervisorDecision.Approve, verdict.Decision);
    }

    [Fact]
    public void Unapproved_system_suggestion_pauses_for_approval()
    {
        var verdict = new AutonomySupervisor().EvaluatePre(
            CreateObjective(NebulaObjectiveOrigin.SystemSuggestion, NebulaObjectiveStatus.Proposed),
            CreateSettings(),
            Now);

        Assert.Equal(NebulaSupervisorDecision.PauseForApproval, verdict.Decision);
    }

    [Fact]
    public void Objective_above_initiative_level_pauses()
    {
        var objective = CreateObjective(
            NebulaObjectiveOrigin.UserDelegated,
            NebulaObjectiveStatus.Ready) with
        {
            InitiativeLevel = NebulaInitiativeLevel.LowRiskLocal
        };

        var verdict = new AutonomySupervisor().EvaluatePre(
            objective,
            CreateSettings() with { InitiativeLevel = NebulaInitiativeLevel.SuggestOnly },
            Now);

        Assert.Equal(NebulaSupervisorDecision.PauseForApproval, verdict.Decision);
    }

    [Fact]
    public void High_risk_objective_requires_low_risk_initiative()
    {
        var objective = CreateObjective(
            NebulaObjectiveOrigin.UserDelegated,
            NebulaObjectiveStatus.Ready) with
        {
            RiskClass = "critical"
        };

        var verdict = new AutonomySupervisor().EvaluatePre(objective, CreateSettings(), Now);

        Assert.Equal(NebulaSupervisorDecision.PauseForApproval, verdict.Decision);
    }

    [Fact]
    public void Exhausted_attempts_fail()
    {
        var objective = CreateObjective(
            NebulaObjectiveOrigin.UserDelegated,
            NebulaObjectiveStatus.Ready) with
        {
            AttemptCount = 3,
            MaxAttempts = 3
        };

        var verdict = new AutonomySupervisor().EvaluatePre(objective, CreateSettings(), Now);

        Assert.Equal(NebulaSupervisorDecision.Fail, verdict.Decision);
    }

    [Fact]
    public void Completed_run_with_evidence_is_approved()
    {
        var objective = CreateObjective(NebulaObjectiveOrigin.UserDelegated, NebulaObjectiveStatus.Running);
        var job = CreateJob();
        var run = CreateRun(
            "Completed",
            steps:
            [
                new AgentStepRecord(
                    Guid.NewGuid(),
                    Guid.NewGuid(),
                    1,
                    1,
                    OperationKind.TerminalCommand,
                    "build",
                    "dotnet build",
                    "/tmp",
                    null,
                    0,
                    true,
                    Now,
                    "ok",
                    null)
            ]);

        var verdict = new AutonomySupervisor().EvaluatePost(objective, job, run, CreateSettings());

        Assert.Equal(NebulaSupervisorDecision.Approve, verdict.Decision);
    }

    [Fact]
    public void Awaiting_approval_pauses()
    {
        var verdict = new AutonomySupervisor().EvaluatePost(
            CreateObjective(NebulaObjectiveOrigin.UserDelegated, NebulaObjectiveStatus.Running),
            CreateJob(),
            CreateRun("AwaitingApproval"),
            CreateSettings());

        Assert.Equal(NebulaSupervisorDecision.PauseForApproval, verdict.Decision);
    }

    [Fact]
    public void Failed_run_retries_until_max_attempts()
    {
        var verdict = new AutonomySupervisor().EvaluatePost(
            CreateObjective(NebulaObjectiveOrigin.UserDelegated, NebulaObjectiveStatus.Running),
            CreateJob() with { Attempt = 2 },
            CreateRun("Failed"),
            CreateSettings() with { MaxAttempts = 3 });

        Assert.Equal(NebulaSupervisorDecision.Fail, verdict.Decision);
    }

    [Fact]
    public void Resource_budget_blocks_when_cpu_is_above_limit()
    {
        var verdict = new AutonomySupervisor().EvaluateResources(
            new NebulaBudget(MaxCpuPercent: 50),
            new Nebula.Core.Telemetry.HostTelemetrySnapshot
            {
                Cpu = new Nebula.Core.Telemetry.HostCpuTelemetry { UsagePercent = 91 }
            });

        Assert.Equal(NebulaSupervisorDecision.Retry, verdict.Decision);
    }

    private static NebulaAutonomySettings CreateSettings() =>
        NebulaAutonomySettings.CreateDefault(
            "user",
            "/tmp/workspace",
            AutonomyProfile.Standard,
            Now) with
        {
            Enabled = true,
            Paused = false
        };

    private static NebulaObjective CreateObjective(
        NebulaObjectiveOrigin origin,
        NebulaObjectiveStatus status) =>
        new(
            Guid.NewGuid(),
            "Prepare the release",
            origin,
            status,
            "Build and tests pass",
            Now,
            UserId: "user",
            InitiativeLevel: NebulaInitiativeLevel.ReadOnlyApproved);

    private static NebulaAutonomyJob CreateJob() => new(
        Guid.NewGuid(),
        Guid.NewGuid(),
        "user",
        "/tmp/workspace",
        NebulaAutonomyJobStatus.Running,
        50,
        0,
        "worker",
        Now.AddMinutes(2),
        Now,
        Now,
        "objective:1",
        Guid.NewGuid(),
        null,
        new NebulaBudget(),
        NebulaJobUsage.Empty,
        Now,
        Now,
        null);

    private static AgentRun CreateRun(
        string status,
        IReadOnlyList<AgentStepRecord>? steps = null) =>
        new(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            "prompt",
            "model",
            status,
            Now,
            Now,
            "response",
            false,
            steps ?? [],
            null,
            [],
            [],
            "/tmp/workspace",
            InteractionMode.Agent,
            [],
            null);
}
