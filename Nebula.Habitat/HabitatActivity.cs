using Nebula.Core.Agent;
using Nebula.Core.Autonomy;
using Nebula.Core.Identity;

namespace Nebula.Habitat;

public enum HabitatActivitySource
{
    None,
    Presence,
    AutonomyJob,
    AgentRun
}

public sealed record HabitatActivity(
    HabitatAvatarState AvatarState,
    HabitatPlace Place,
    string ActivityLabel,
    string Reason,
    string? ObjectiveTitle,
    Guid? ObjectiveId,
    Guid? JobId,
    Guid? RunId,
    string? RunStatus,
    int CompletedSteps,
    int TotalSteps,
    double? Progress,
    bool IsStale,
    DateTimeOffset ObservedAt,
    HabitatActivitySource Source);

public sealed record HabitatActivityInput(
    NebulaEffectivePresence? Presence,
    NebulaAutonomyJob? ActiveJob,
    NebulaObjective? Objective,
    AgentRun? Run,
    DateTimeOffset Now);

public static class HabitatActivityMapper
{
    public static HabitatActivity Map(HabitatActivityInput input)
    {
        var job = input.ActiveJob;
        var run = input.Run;
        var objectiveTitle = input.Objective?.Title;

        if (job is not null)
        {
            var runStatus = run?.Status;
            if (job.Status == NebulaAutonomyJobStatus.WaitingApproval)
            {
                return Create(
                    HabitatAvatarState.Waiting,
                    "Aguardando aprovacao",
                    $"O job {job.Id:D} aguarda sua aprovacao.",
                    objectiveTitle,
                    job,
                    run,
                    input.Now,
                    HabitatActivitySource.AutonomyJob,
                    isStale: false);
            }

            if (job.Status is NebulaAutonomyJobStatus.Running or NebulaAutonomyJobStatus.Leased)
            {
                var researching = run?.Steps.LastOrDefault()?.OperationKind
                    is Nebula.Core.Operations.OperationKind.Research
                    or Nebula.Core.Operations.OperationKind.Learning;
                return Create(
                    researching ? HabitatAvatarState.Researching : HabitatAvatarState.Working,
                    researching ? "Pesquisando" : "Trabalhando",
                    objectiveTitle is null
                        ? $"O job {job.Id:D} esta em execucao real."
                        : $"Trabalhando no objetivo: {objectiveTitle}",
                    objectiveTitle,
                    job,
                    run,
                    input.Now,
                    HabitatActivitySource.AutonomyJob,
                    isStale: false);
            }
        }

        if (input.Presence is not null)
        {
            var mapped = MapPresence(input.Presence, run, input.Now);
            return mapped with
            {
                ObjectiveTitle = objectiveTitle,
                ObjectiveId = input.Objective?.Id,
                JobId = job?.Id,
                RunStatus = run?.Status
            };
        }

        if (run is not null && AgentRunStates.IsInterruptedCandidate(run.Status))
        {
            var researching = run.Steps.LastOrDefault()?.OperationKind
                is Nebula.Core.Operations.OperationKind.Research
                or Nebula.Core.Operations.OperationKind.Learning;
            return Create(
                researching ? HabitatAvatarState.Researching : HabitatAvatarState.Working,
                researching ? "Pesquisando" : "Trabalhando",
                $"O run {run.Id:D} esta em execucao real.",
                objectiveTitle,
                job,
                run,
                input.Now,
                HabitatActivitySource.AgentRun,
                isStale: false);
        }

        return new HabitatActivity(
            HabitatAvatarState.Offline,
            HabitatPlace.Offline,
            "Indisponivel",
            "Nenhuma atividade real comprovada por heartbeat recente.",
            objectiveTitle,
            input.Objective?.Id,
            job?.Id,
            run?.Id,
            run?.Status,
            run?.Steps.Count ?? 0,
            0,
            null,
            IsStale: true,
            input.Now,
            HabitatActivitySource.None);
    }

    private static HabitatActivity MapPresence(
        NebulaEffectivePresence presence,
        AgentRun? run,
        DateTimeOffset now)
    {
        if (presence.IsStale)
        {
            return new HabitatActivity(
                HabitatAvatarState.Offline,
                HabitatPlace.Offline,
                "Indisponivel",
                "A ultima presenca registrada esta desatualizada (sem heartbeat).",
                null,
                null,
                null,
                run?.Id,
                run?.Status,
                run?.Steps.Count ?? 0,
                0,
                null,
                IsStale: true,
                now,
                HabitatActivitySource.Presence);
        }

        var state = presence.State;
        var (avatar, place, label) = state.Status switch
        {
            NebulaPresenceStatus.Working => (
                HabitatAvatarState.Working, HabitatPlace.Office, "Trabalhando"),
            NebulaPresenceStatus.Researching => (
                HabitatAvatarState.Researching, HabitatPlace.Library, "Pesquisando"),
            NebulaPresenceStatus.Thinking => (
                HabitatAvatarState.Thinking, HabitatPlace.Office, "Pensando"),
            NebulaPresenceStatus.WaitingForUser => (
                HabitatAvatarState.Waiting, HabitatPlace.Lounge, "Aguardando voce"),
            NebulaPresenceStatus.Blocked => (
                HabitatAvatarState.Blocked, HabitatPlace.Laboratory, "Bloqueado"),
            NebulaPresenceStatus.Resting => (
                HabitatAvatarState.Resting, HabitatPlace.RestArea, "Descansando"),
            NebulaPresenceStatus.Offline => (
                HabitatAvatarState.Offline, HabitatPlace.Offline, "Indisponivel"),
            _ => (HabitatAvatarState.Idle, HabitatPlace.Lounge, "Ocioso")
        };

        return new HabitatActivity(
            avatar,
            place,
            state.CurrentActivity ?? label,
            state.Reason,
            null,
            null,
            null,
            run?.Id,
            run?.Status,
            run?.Steps.Count ?? 0,
            0,
            null,
            IsStale: false,
            state.EffectiveLastSeen,
            HabitatActivitySource.Presence);
    }

    private static HabitatActivity Create(
        HabitatAvatarState avatar,
        string label,
        string reason,
        string? objectiveTitle,
        NebulaAutonomyJob? job,
        AgentRun? run,
        DateTimeOffset now,
        HabitatActivitySource source,
        bool isStale)
    {
        var steps = run?.Steps.Count ?? job?.Usage.Steps ?? 0;
        return new HabitatActivity(
            avatar,
            HabitatActivityMapper.PlaceFor(avatar),
            label,
            reason,
            objectiveTitle,
            job?.ObjectiveId,
            job?.Id,
            run?.Id ?? job?.RunId,
            run?.Status,
            (int)Math.Min(int.MaxValue, steps),
            0,
            null,
            isStale,
            now,
            source);
    }

    public static HabitatPlace PlaceFor(HabitatAvatarState avatar) => avatar switch
    {
        HabitatAvatarState.Working or HabitatAvatarState.Thinking => HabitatPlace.Office,
        HabitatAvatarState.Researching => HabitatPlace.Library,
        HabitatAvatarState.Blocked => HabitatPlace.Laboratory,
        HabitatAvatarState.Waiting or HabitatAvatarState.Idle => HabitatPlace.Lounge,
        HabitatAvatarState.Resting => HabitatPlace.RestArea,
        _ => HabitatPlace.Offline
    };
}
