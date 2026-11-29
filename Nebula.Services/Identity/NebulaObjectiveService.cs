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

    public Task<NebulaObjective> CreateIfAbsentAsync(
        NebulaObjective objective,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(objective);
        if (!objective.IsValid(out var error))
        {
            throw new ArgumentException(error, nameof(objective));
        }

        return store.CreateIfAbsentAsync(objective, cancellationToken);
    }
}
