using Nebula.Core.Identity;

namespace Nebula.Services.Identity;

public sealed class NebulaIdentityService(INebulaStateStore store)
{
    public async Task<NebulaIdentityManifest?> GetIdentityAsync(CancellationToken cancellationToken = default)
    {
        var manifest = await store.GetIdentityAsync(cancellationToken);
        if (manifest is not null && !manifest.IsValid(out var error))
        {
            throw new InvalidOperationException($"Persisted Nebula identity is invalid or needs migration: {error}");
        }

        return manifest;
    }

    public async Task SaveIdentityAsync(
        NebulaIdentityManifest manifest,
        CancellationToken cancellationToken = default,
        string source = "operator")
    {
        ArgumentNullException.ThrowIfNull(manifest);
        if (!manifest.IsValid(out var error))
        {
            throw new ArgumentException(error, nameof(manifest));
        }

        await store.SaveIdentityAsync(manifest, cancellationToken, source);
    }

    public async Task<NebulaPresenceState?> GetPresenceAsync(CancellationToken cancellationToken = default)
    {
        var state = await store.GetPresenceAsync(cancellationToken);
        if (state is not null && !state.IsValid(out var error))
        {
            throw new InvalidOperationException($"Persisted Nebula presence state is invalid: {error}");
        }

        return state;
    }

    public async Task SavePresenceAsync(
        NebulaPresenceState state,
        CancellationToken cancellationToken = default,
        string source = "operator")
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!state.IsValid(out var error))
        {
            throw new ArgumentException(error, nameof(state));
        }

        await store.SavePresenceAsync(state, cancellationToken, source);
    }

    public Task<IReadOnlyList<NebulaStateAuditEvent>> GetRecentAuditAsync(
        int limit = 100,
        CancellationToken cancellationToken = default) =>
        store.GetRecentAuditAsync(limit, cancellationToken);

    public Task DeleteIdentityAndPresenceAsync(CancellationToken cancellationToken = default) =>
        store.DeleteIdentityAndPresenceAsync(cancellationToken);
}
