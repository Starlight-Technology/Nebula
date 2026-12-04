using System.Security.Cryptography;
using System.Text;

namespace Nebula.Core.Identity;

/// <summary>
/// Identifies a presence writer. The owner keeps independent processes (web,
/// agent worker, autonomy worker) from overwriting each other's real activity.
/// </summary>
public sealed record NebulaPresenceScope(string UserId, string Workspace, string Owner)
{
    public static NebulaPresenceScope Create(string? userId, string? workspace, string? owner) =>
        new(
            Normalize(userId, "default"),
            workspace?.Trim() ?? string.Empty,
            Normalize(owner, "default"));

    public NebulaPresenceScope Normalized() =>
        Create(UserId, Workspace, Owner);

    public string ToStorageKey()
    {
        var raw = $"{UserId}\u001f{Workspace}\u001f{Owner}";
        var hash = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
        return hash[..48].ToLowerInvariant();
    }

    private static string Normalize(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
}

public sealed record NebulaPresenceRecord(
    NebulaPresenceScope Scope,
    NebulaPresenceState State);

/// <summary>
/// The presence that should be shown after combining every writer for a scope.
/// Stale writers are ignored so the UI never reports activity that is no longer
/// backed by a live heartbeat.
/// </summary>
public sealed record NebulaEffectivePresence(
    NebulaPresenceScope Scope,
    NebulaPresenceState State,
    bool IsStale);

public interface INebulaPresenceStore
{
    Task<NebulaPresenceRecord?> GetAsync(
        NebulaPresenceScope scope,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NebulaPresenceRecord>> GetAllAsync(
        CancellationToken cancellationToken = default);

    Task SaveAsync(
        NebulaPresenceRecord record,
        CancellationToken cancellationToken = default,
        string source = "presence");

    Task HeartbeatAsync(
        NebulaPresenceScope scope,
        DateTimeOffset at,
        CancellationToken cancellationToken = default);

    Task DeleteAsync(
        NebulaPresenceScope scope,
        CancellationToken cancellationToken = default,
        string source = "presence");

    Task DeleteAllAsync(
        CancellationToken cancellationToken = default,
        string source = "presence");
}

public static class NebulaPresenceSelector
{
    public static readonly TimeSpan DefaultFreshFor = TimeSpan.FromSeconds(90);

    private static readonly NebulaPresenceStatus[] Priority =
    [
        NebulaPresenceStatus.WaitingForUser,
        NebulaPresenceStatus.Blocked,
        NebulaPresenceStatus.Working,
        NebulaPresenceStatus.Researching,
        NebulaPresenceStatus.Thinking,
        NebulaPresenceStatus.Resting,
        NebulaPresenceStatus.Idle,
        NebulaPresenceStatus.Offline
    ];

    public static NebulaEffectivePresence? Select(
        IReadOnlyList<NebulaPresenceRecord> records,
        DateTimeOffset now,
        TimeSpan? freshFor = null)
    {
        if (records.Count == 0)
        {
            return null;
        }

        var ttl = freshFor ?? DefaultFreshFor;
        var fresh = records
            .Where(record => now - record.State.EffectiveLastSeen <= ttl)
            .ToList();
        if (fresh.Count > 0)
        {
            var best = fresh
                .OrderBy(record => PriorityIndex(record.State.Status))
                .ThenByDescending(record => record.State.EffectiveLastSeen)
                .First();
            return new NebulaEffectivePresence(best.Scope, best.State, IsStale: false);
        }

        var mostRecent = records
            .OrderByDescending(record => record.State.EffectiveLastSeen)
            .First();
        return new NebulaEffectivePresence(mostRecent.Scope, mostRecent.State, IsStale: true);
    }

    private static int PriorityIndex(NebulaPresenceStatus status)
    {
        var index = Array.IndexOf(Priority, status);
        return index < 0 ? Priority.Length : index;
    }
}
