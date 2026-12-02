using Nebula.Core.Identity;

namespace Nebula.Services.Identity;

public sealed class InMemoryNebulaObjectiveStore : INebulaObjectiveStore
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Dictionary<Guid, NebulaObjective> objectives = [];

    public async Task<NebulaObjective?> GetAsync(Guid objectiveId, CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try { return objectives.GetValueOrDefault(objectiveId); }
        finally { gate.Release(); }
    }

    public async Task<IReadOnlyList<NebulaObjective>> GetRecentAsync(
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            return objectives.Values
                .OrderByDescending(objective => objective.CreatedAt)
                .Take(Math.Clamp(limit, 1, 500))
                .ToList();
        }
        finally { gate.Release(); }
    }

    public async Task<NebulaObjective> CreateIfAbsentAsync(
        NebulaObjective objective,
        CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (objectives.TryGetValue(objective.Id, out var existing))
            {
                return existing;
            }

            var stored = objective.Version == Guid.Empty
                ? objective with { Version = Guid.NewGuid() }
                : objective;
            objectives.Add(stored.Id, stored);
            return stored;
        }
        finally { gate.Release(); }
    }

    public async Task<NebulaObjective?> UpdateAsync(
        NebulaObjective objective,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(objective);
        if (!objective.IsValid(out var error))
        {
            throw new ArgumentException(error, nameof(objective));
        }

        await gate.WaitAsync(cancellationToken);
        try
        {
            if (!objectives.TryGetValue(objective.Id, out var existing))
            {
                return null;
            }

            if (objective.Version != Guid.Empty
                && existing.Version != Guid.Empty
                && objective.Version != existing.Version)
            {
                throw new InvalidOperationException(
                    "The objective was modified by another operation. Reload and try again.");
            }

            foreach (var dependency in objective.Dependencies)
            {
                if (!objectives.ContainsKey(dependency))
                {
                    throw new ArgumentException(
                        $"Objective dependency '{dependency}' does not exist.",
                        nameof(objective));
                }
            }

            var updated = objective with { Version = Guid.NewGuid() };
            objectives[updated.Id] = updated;
            return updated;
        }
        finally { gate.Release(); }
    }

    public async Task<IReadOnlyList<NebulaObjective>> GetByStatusAsync(
        NebulaObjectiveStatus status,
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            return objectives.Values
                .Where(objective => objective.Status == status)
                .OrderByDescending(objective => objective.Priority)
                .ThenBy(objective => objective.CreatedAt)
                .Take(Math.Clamp(limit, 1, 500))
                .ToList();
        }
        finally { gate.Release(); }
    }

    public async Task<IReadOnlyList<NebulaObjective>> GetRunnableAsync(
        string userId,
        DateTimeOffset now,
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            return objectives.Values
                .Where(objective => string.IsNullOrEmpty(objective.UserId) || objective.UserId == userId)
                .Where(objective => objective.Status == NebulaObjectiveStatus.Ready)
                .Where(objective => objective.DueAt is null || objective.DueAt <= now)
                .Where(objective => objective.Dependencies.All(dependency =>
                    objectives.TryGetValue(dependency, out var target)
                    && target.Status == NebulaObjectiveStatus.Completed))
                .OrderByDescending(objective => objective.GetSchedulingPriority(now))
                .ThenByDescending(objective => objective.Priority)
                .ThenBy(objective => objective.DueAt ?? DateTimeOffset.MaxValue)
                .ThenBy(objective => objective.CreatedAt)
                .Take(Math.Clamp(limit, 1, 500))
                .ToList();
        }
        finally { gate.Release(); }
    }

    public async Task<bool> DeleteAsync(Guid objectiveId, CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try { return objectives.Remove(objectiveId); }
        finally { gate.Release(); }
    }
}
