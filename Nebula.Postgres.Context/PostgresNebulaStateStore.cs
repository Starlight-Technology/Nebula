using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Nebula.Core.Identity;
using Nebula.Postgres.Context.Entities;

namespace Nebula.Postgres.Context;

public sealed class PostgresNebulaStateStore(PostgresContext context) : INebulaStateStore
{
    private const string StateKey = "default";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<NebulaIdentityManifest?> GetIdentityAsync(CancellationToken cancellationToken = default)
    {
        var json = await context.NebulaStates.AsNoTracking()
            .Where(state => state.StateKey == StateKey)
            .Select(state => state.IdentityJson)
            .SingleOrDefaultAsync(cancellationToken);
        return json is null ? null : JsonSerializer.Deserialize<NebulaIdentityManifest>(json, JsonOptions);
    }

    public async Task SaveIdentityAsync(
        NebulaIdentityManifest manifest,
        CancellationToken cancellationToken = default,
        string source = "operator")
    {
        var entity = await GetOrCreateAsync(cancellationToken);
        var json = JsonSerializer.Serialize(manifest, JsonOptions);
        entity.IdentityJson = json;
        entity.UpdatedAt = DateTimeOffset.UtcNow;
        entity.Version = Guid.NewGuid();
        AddAudit(NebulaLifeEventKind.IdentityUpdated, DateTimeOffset.UtcNow, source);
        await TrimAuditAsync(cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task<NebulaPresenceState?> GetPresenceAsync(CancellationToken cancellationToken = default)
    {
        var json = await context.NebulaStates.AsNoTracking()
            .Where(state => state.StateKey == StateKey)
            .Select(state => state.PresenceJson)
            .SingleOrDefaultAsync(cancellationToken);
        return json is null ? null : JsonSerializer.Deserialize<NebulaPresenceState>(json, JsonOptions);
    }

    public async Task SavePresenceAsync(
        NebulaPresenceState state,
        CancellationToken cancellationToken = default,
        string source = "operator")
    {
        var entity = await GetOrCreateAsync(cancellationToken);
        var json = JsonSerializer.Serialize(state, JsonOptions);
        entity.PresenceJson = json;
        entity.UpdatedAt = DateTimeOffset.UtcNow;
        entity.Version = Guid.NewGuid();
        AddAudit(NebulaLifeEventKind.PresenceChanged, DateTimeOffset.UtcNow, source);
        await TrimAuditAsync(cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<NebulaStateAuditEvent>> GetRecentAuditAsync(
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        var entries = await context.NebulaStateAudit.AsNoTracking()
            .OrderByDescending(entry => entry.OccurredAt)
            .Take(Math.Clamp(limit, 1, 500))
            .ToListAsync(cancellationToken);
        return entries.Select(entry => new NebulaStateAuditEvent(
            entry.Id,
            (NebulaLifeEventKind)entry.Kind,
            entry.OccurredAt,
            entry.Source,
            entry.ContextId)).ToList();
    }

    public async Task DeleteIdentityAndPresenceAsync(
        CancellationToken cancellationToken = default,
        string source = "operator")
    {
        var entity = await context.NebulaStates.SingleOrDefaultAsync(
            state => state.StateKey == StateKey,
            cancellationToken);
        if (entity is not null)
        {
            context.NebulaStates.Remove(entity);
        }

        AddAudit(NebulaLifeEventKind.OperatorDataErased, DateTimeOffset.UtcNow, source);
        await TrimAuditAsync(cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
    }

    private async Task<NebulaStateEntity> GetOrCreateAsync(CancellationToken cancellationToken)
    {
        var entity = await context.NebulaStates.SingleOrDefaultAsync(
            state => state.StateKey == StateKey,
            cancellationToken);
        if (entity is not null)
        {
            return entity;
        }

        entity = new NebulaStateEntity { StateKey = StateKey };
        context.NebulaStates.Add(entity);
        return entity;
    }

    private void AddAudit(NebulaLifeEventKind kind, DateTimeOffset occurredAt, string source)
    {
        context.NebulaStateAudit.Add(new NebulaStateAuditEntity
        {
            Id = Guid.NewGuid(),
            Kind = (int)kind,
            OccurredAt = occurredAt,
            Source = NormalizeSource(source),
        });
    }

    private static string NormalizeSource(string? source)
    {
        var value = string.IsNullOrWhiteSpace(source) ? "unknown" : source.Trim();
        return value.Length <= 128 ? value : value[..128];
    }

    private async Task TrimAuditAsync(CancellationToken cancellationToken)
    {
        var excessIds = await context.NebulaStateAudit.AsNoTracking()
            .OrderByDescending(entry => entry.OccurredAt)
            .Skip(499)
            .Select(entry => entry.Id)
            .ToListAsync(cancellationToken);
        if (excessIds.Count > 0)
        {
            var excess = await context.NebulaStateAudit
                .Where(entry => excessIds.Contains(entry.Id))
                .ToListAsync(cancellationToken);
            context.NebulaStateAudit.RemoveRange(excess);
        }
    }

    internal async Task<NebulaStateAuditEntity> AddObjectiveCreatedAuditAsync(
        NebulaObjective objective,
        CancellationToken cancellationToken)
    {
        var auditEvent = new NebulaStateAuditEntity
        {
            Id = Guid.NewGuid(),
            Kind = (int)NebulaLifeEventKind.ObjectiveCreated,
            OccurredAt = DateTimeOffset.UtcNow,
            Source = objective.Origin == NebulaObjectiveOrigin.UserDelegated
                ? "user-delegated"
                : "system-suggestion"
        };
        context.NebulaStateAudit.Add(auditEvent);
        await TrimAuditAsync(cancellationToken);
        return auditEvent;
    }
}
