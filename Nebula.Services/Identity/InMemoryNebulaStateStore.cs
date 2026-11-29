using Nebula.Core.Identity;

namespace Nebula.Services.Identity;

public sealed class InMemoryNebulaStateStore : INebulaStateStore
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private NebulaIdentityManifest? identity;
    private NebulaPresenceState? presence;
    private readonly List<NebulaStateAuditEvent> audit = [];

    public async Task<NebulaIdentityManifest?> GetIdentityAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try { return identity; }
        finally { gate.Release(); }
    }

    public async Task SaveIdentityAsync(
        NebulaIdentityManifest manifest,
        CancellationToken cancellationToken = default,
        string source = "operator")
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            identity = manifest;
            AddAudit(NebulaLifeEventKind.IdentityUpdated, DateTimeOffset.UtcNow, source);
        }
        finally { gate.Release(); }
    }

    public async Task<NebulaPresenceState?> GetPresenceAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try { return presence; }
        finally { gate.Release(); }
    }

    public async Task SavePresenceAsync(
        NebulaPresenceState state,
        CancellationToken cancellationToken = default,
        string source = "operator")
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            presence = state;
            AddAudit(NebulaLifeEventKind.PresenceChanged, DateTimeOffset.UtcNow, source);
        }
        finally { gate.Release(); }
    }

    public async Task<IReadOnlyList<NebulaStateAuditEvent>> GetRecentAuditAsync(
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            return audit.OrderByDescending(entry => entry.OccurredAt)
                .Take(Math.Clamp(limit, 1, 500))
                .ToList();
        }
        finally { gate.Release(); }
    }

    public async Task DeleteIdentityAndPresenceAsync(
        CancellationToken cancellationToken = default,
        string source = "operator")
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            identity = null;
            presence = null;
            AddAudit(NebulaLifeEventKind.OperatorDataErased, DateTimeOffset.UtcNow, source);
        }
        finally { gate.Release(); }
    }

    private void AddAudit(NebulaLifeEventKind kind, DateTimeOffset occurredAt, string source)
    {
        var normalizedSource = string.IsNullOrWhiteSpace(source) ? "unknown" : source.Trim();
        if (normalizedSource.Length > 128)
        {
            normalizedSource = normalizedSource[..128];
        }
        audit.Add(new NebulaStateAuditEvent(Guid.NewGuid(), kind, occurredAt, normalizedSource, null));
        if (audit.Count > 500)
        {
            audit.RemoveRange(0, audit.Count - 500);
        }
    }
}
