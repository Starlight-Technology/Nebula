using Nebula.Core.Identity;

namespace Nebula.Services.Identity;

/// <summary>
/// Validates and persists scoped operational presence. Each process writes under
/// its own <see cref="NebulaPresenceScope.Owner"/> so a live worker is never
/// overwritten by an idle UI host.
/// </summary>
public sealed class NebulaPresenceService(INebulaPresenceStore store)
{
    public async Task<NebulaPresenceRecord?> GetAsync(
        NebulaPresenceScope scope,
        CancellationToken cancellationToken = default) =>
        await store.GetAsync(scope.Normalized(), cancellationToken);

    public async Task<IReadOnlyList<NebulaPresenceRecord>> GetAllAsync(
        CancellationToken cancellationToken = default) =>
        await store.GetAllAsync(cancellationToken);

    public async Task SaveAsync(
        NebulaPresenceScope scope,
        NebulaPresenceState state,
        CancellationToken cancellationToken = default,
        string source = "presence")
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!state.IsValid(out var error))
        {
            throw new ArgumentException(error, nameof(state));
        }

        await store.SaveAsync(
            new NebulaPresenceRecord(scope.Normalized(), state),
            cancellationToken,
            source);
    }

    public Task HeartbeatAsync(
        NebulaPresenceScope scope,
        DateTimeOffset at,
        CancellationToken cancellationToken = default) =>
        store.HeartbeatAsync(scope.Normalized(), at, cancellationToken);

    public async Task<NebulaEffectivePresence?> GetEffectiveAsync(
        DateTimeOffset now,
        TimeSpan? freshFor = null,
        CancellationToken cancellationToken = default)
    {
        var records = await store.GetAllAsync(cancellationToken);
        return NebulaPresenceSelector.Select(records, now, freshFor);
    }

    public Task DeleteAsync(
        NebulaPresenceScope scope,
        CancellationToken cancellationToken = default,
        string source = "presence") =>
        store.DeleteAsync(scope.Normalized(), cancellationToken, source);

    public Task DeleteAllAsync(
        CancellationToken cancellationToken = default,
        string source = "presence") =>
        store.DeleteAllAsync(cancellationToken, source);
}
