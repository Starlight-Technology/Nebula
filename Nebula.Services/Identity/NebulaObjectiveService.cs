using Nebula.Core.Autonomy;
using Nebula.Core.Identity;

namespace Nebula.Services.Identity;

public sealed class NebulaObjectiveService(INebulaObjectiveStore store)
{
    public Task<NebulaObjective?> GetAsync(Guid objectiveId, CancellationToken cancellationToken = default) =>
        store.GetAsync(objectiveId, cancellationToken);

    public Task<IReadOnlyList<NebulaObjective>> GetRecentAsync(
        int limit = 50,
        CancellationToken cancellationToken = default) =>
        store.GetRecentAsync(limit, cancellationToken);

    public Task<IReadOnlyList<NebulaObjective>> GetByStatusAsync(
        NebulaObjectiveStatus status,
        int limit = 100,
        CancellationToken cancellationToken = default) =>
        store.GetByStatusAsync(status, limit, cancellationToken);

    public Task<IReadOnlyList<NebulaObjective>> GetRunnableAsync(
        string userId,
        DateTimeOffset now,
        int limit = 100,
        CancellationToken cancellationToken = default) =>
        store.GetRunnableAsync(userId, now, limit, cancellationToken);

    public async Task<NebulaObjective> CreateIfAbsentAsync(
        NebulaObjective objective,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(objective);
        objective = Normalize(objective);
        if (!objective.IsValid(out var error))
        {
            throw new ArgumentException(error, nameof(objective));
        }

        await ValidateDependenciesAsync(objective, cancellationToken);
        await ValidateNoCycleAsync(objective, cancellationToken);
        return await store.CreateIfAbsentAsync(objective, cancellationToken);
    }

    public async Task<NebulaObjective> UpdateAsync(
        NebulaObjective objective,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(objective);
        objective = Normalize(objective);
        if (!objective.IsValid(out var error))
        {
            throw new ArgumentException(error, nameof(objective));
        }

        await ValidateDependenciesAsync(objective, cancellationToken);
        await ValidateNoCycleAsync(objective, cancellationToken);
        return await store.UpdateAsync(objective, cancellationToken)
            ?? throw new InvalidOperationException($"Objective '{objective.Id}' was not found.");
    }

    public async Task<NebulaObjective> ApproveSuggestionAsync(
        Guid objectiveId,
        string approvedBy,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(approvedBy);
        var objective = await store.GetAsync(objectiveId, cancellationToken)
            ?? throw new InvalidOperationException($"Objective '{objectiveId}' was not found.");

        if (objective.Origin != NebulaObjectiveOrigin.SystemSuggestion)
        {
            throw new InvalidOperationException("Only system suggestions require explicit approval.");
        }

        if (objective.Status != NebulaObjectiveStatus.Proposed)
        {
            throw new InvalidOperationException("Only proposed suggestions can be approved.");
        }

        return await UpdateAsync(
            objective with
            {
                Status = NebulaObjectiveStatus.Ready,
                ApprovedAt = DateTimeOffset.UtcNow,
                ApprovedBy = approvedBy.Trim()
            },
            cancellationToken);
    }

    public async Task<NebulaObjective> ChangeStatusAsync(
        Guid objectiveId,
        NebulaObjectiveStatus status,
        CancellationToken cancellationToken = default)
    {
        var objective = await store.GetAsync(objectiveId, cancellationToken)
            ?? throw new InvalidOperationException($"Objective '{objectiveId}' was not found.");

        if (objective.Origin == NebulaObjectiveOrigin.SystemSuggestion
            && status == NebulaObjectiveStatus.Ready
            && objective.ApprovedAt is null)
        {
            throw new InvalidOperationException(
                "A system suggestion cannot run before explicit operator approval.");
        }

        return await UpdateAsync(objective with { Status = status }, cancellationToken);
    }

    public Task<bool> DeleteAsync(Guid objectiveId, CancellationToken cancellationToken = default) =>
        store.DeleteAsync(objectiveId, cancellationToken);

    public async Task<bool> CanRunAsync(
        NebulaObjective objective,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(objective);
        if (objective.Status != NebulaObjectiveStatus.Ready)
        {
            return false;
        }

        if (objective.DueAt is not null && objective.DueAt > now)
        {
            return false;
        }

        if (objective.Dependencies.Count == 0)
        {
            return true;
        }

        foreach (var dependency in objective.Dependencies)
        {
            var target = await store.GetAsync(dependency, cancellationToken);
            if (target is null || target.Status != NebulaObjectiveStatus.Completed)
            {
                return false;
            }
        }

        return true;
    }

    private static NebulaObjective Normalize(NebulaObjective objective) =>
        objective with
        {
            Title = objective.Title?.Trim() ?? string.Empty,
            SuccessCriteria = objective.SuccessCriteria?.Trim() ?? string.Empty,
            WorkspaceRoot = string.IsNullOrWhiteSpace(objective.WorkspaceRoot)
                ? null
                : objective.WorkspaceRoot.Trim(),
            RiskClass = string.IsNullOrWhiteSpace(objective.RiskClass)
                ? "local"
                : objective.RiskClass.Trim(),
            DependsOn = objective.DependsOn?
                .Where(dependency => dependency != Guid.Empty)
                .Distinct()
                .ToList() ?? [],
            Priority = Math.Clamp(objective.Priority, 0, 100),
            MaxAttempts = Math.Clamp(objective.MaxAttempts, 1, 20)
        };

    private async Task ValidateDependenciesAsync(
        NebulaObjective objective,
        CancellationToken cancellationToken)
    {
        foreach (var dependency in objective.Dependencies)
        {
            var target = await store.GetAsync(dependency, cancellationToken);
            if (target is null)
            {
                throw new ArgumentException(
                    $"Objective dependency '{dependency}' does not exist.",
                    nameof(objective));
            }
        }
    }

    private async Task ValidateNoCycleAsync(
        NebulaObjective objective,
        CancellationToken cancellationToken)
    {
        var visited = new HashSet<Guid>();
        var stack = new Stack<Guid>(objective.Dependencies);
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            if (current == objective.Id)
            {
                throw new ArgumentException(
                    "Objective dependencies cannot form a cycle.",
                    nameof(objective));
            }

            if (!visited.Add(current))
            {
                continue;
            }

            var target = await store.GetAsync(current, cancellationToken);
            if (target is null)
            {
                continue;
            }

            foreach (var dependency in target.Dependencies)
            {
                stack.Push(dependency);
            }
        }
    }
}
