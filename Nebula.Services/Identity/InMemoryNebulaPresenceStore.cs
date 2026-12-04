using Nebula.Core.Identity;

namespace Nebula.Services.Identity;

public sealed class InMemoryNebulaPresenceStore : INebulaPresenceStore
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Dictionary<string, NebulaPresenceRecord> records = new(StringComparer.Ordinal);

    public async Task<NebulaPresenceRecord?> GetAsync(
        NebulaPresenceScope scope,
        CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            return records.TryGetValue(Key(scope), out var record) ? record : null;
        }
        finally { gate.Release(); }
    }

    public async Task<IReadOnlyList<NebulaPresenceRecord>> GetAllAsync(
        CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            return records.Values.ToList();
        }
        finally { gate.Release(); }
    }

    public async Task SaveAsync(
        NebulaPresenceRecord record,
        CancellationToken cancellationToken = default,
        string source = "presence")
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            records[Key(record.Scope)] = record;
        }
        finally { gate.Release(); }
    }

    public async Task HeartbeatAsync(
        NebulaPresenceScope scope,
        DateTimeOffset at,
        CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (records.TryGetValue(Key(scope), out var record))
            {
                records[Key(scope)] = record with
                {
                    State = record.State with { HeartbeatAt = at, LastSeenAt = at }
                };
            }
        }
        finally { gate.Release(); }
    }

    public async Task DeleteAsync(
        NebulaPresenceScope scope,
        CancellationToken cancellationToken = default,
        string source = "presence")
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            records.Remove(Key(scope));
        }
        finally { gate.Release(); }
    }

    public async Task DeleteAllAsync(
        CancellationToken cancellationToken = default,
        string source = "presence")
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            records.Clear();
        }
        finally { gate.Release(); }
    }

    private static string Key(NebulaPresenceScope scope) =>
        $"{scope.Normalized().ToStorageKey()}";
}
