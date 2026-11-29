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

            objectives.Add(objective.Id, objective);
            return objective;
        }
        finally { gate.Release(); }
    }
}
