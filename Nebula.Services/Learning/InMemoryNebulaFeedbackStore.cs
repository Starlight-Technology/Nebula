using Nebula.Core.Learning;

namespace Nebula.Services.Learning;

public sealed class InMemoryNebulaFeedbackStore : INebulaFeedbackStore
{
    private readonly List<NebulaFeedbackEntry> entries = [];
    private readonly Lock gate = new();

    public Task AddAsync(
        NebulaFeedbackEntry entry,
        CancellationToken cancellationToken = default)
    {
        lock (gate)
        {
            entries.Add(entry);
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<NebulaFeedbackEntry>> GetRecentAsync(
        string userId,
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        lock (gate)
        {
            IReadOnlyList<NebulaFeedbackEntry> result = entries
                .Where(entry => entry.UserId == userId)
                .OrderByDescending(entry => entry.CreatedAt)
                .Take(Math.Clamp(limit, 1, 500))
                .ToList();
            return Task.FromResult(result);
        }
    }

    public Task<int> DeleteAllAsync(
        string userId,
        CancellationToken cancellationToken = default)
    {
        lock (gate)
        {
            var removed = entries.RemoveAll(entry => entry.UserId == userId);
            return Task.FromResult(removed);
        }
    }
}
