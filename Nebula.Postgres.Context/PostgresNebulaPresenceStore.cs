using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Nebula.Core.Identity;
using Nebula.Postgres.Context.Entities;

namespace Nebula.Postgres.Context;

/// <summary>
/// Stores scoped presence records as additional rows in <c>nebula_state</c>,
/// keyed by a stable hash of (user, workspace, owner). Identity stays on the
/// legacy <c>default</c> row, so no schema migration is required.
/// </summary>
public sealed class PostgresNebulaPresenceStore(PostgresContext context) : INebulaPresenceStore
{
    private const string PresencePrefix = "presence:";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<NebulaPresenceRecord?> GetAsync(
        NebulaPresenceScope scope,
        CancellationToken cancellationToken = default)
    {
        var key = BuildKey(scope);
        var json = await context.NebulaStates.AsNoTracking()
            .Where(state => state.StateKey == key)
            .Select(state => state.PresenceJson)
            .SingleOrDefaultAsync(cancellationToken);
        return Deserialize(json);
    }

    public async Task<IReadOnlyList<NebulaPresenceRecord>> GetAllAsync(
        CancellationToken cancellationToken = default)
    {
        var payloads = await context.NebulaStates.AsNoTracking()
            .Where(state => state.StateKey.StartsWith(PresencePrefix))
            .Select(state => state.PresenceJson)
            .ToListAsync(cancellationToken);
        return payloads
            .Select(Deserialize)
            .Where(record => record is not null)
            .Select(record => record!)
            .ToList();
    }

    public async Task SaveAsync(
        NebulaPresenceRecord record,
        CancellationToken cancellationToken = default,
        string source = "presence")
    {
        var entity = await GetOrCreateAsync(record.Scope, cancellationToken);
        entity.PresenceJson = JsonSerializer.Serialize(record, JsonOptions);
        entity.UpdatedAt = DateTimeOffset.UtcNow;
        entity.Version = Guid.NewGuid();
        AddAudit(source);
        await TrimAuditAsync(cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task HeartbeatAsync(
        NebulaPresenceScope scope,
        DateTimeOffset at,
        CancellationToken cancellationToken = default)
    {
        var key = BuildKey(scope);
        var entity = await context.NebulaStates.SingleOrDefaultAsync(
            state => state.StateKey == key,
            cancellationToken);
        if (entity is null || entity.PresenceJson is null)
        {
            return;
        }

        var record = Deserialize(entity.PresenceJson);
        if (record is null)
        {
            return;
        }

        entity.PresenceJson = JsonSerializer.Serialize(
            record with
            {
                State = record.State with { LastSeenAt = at, HeartbeatAt = at }
            },
            JsonOptions);
        entity.UpdatedAt = DateTimeOffset.UtcNow;
        entity.Version = Guid.NewGuid();
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAsync(
        NebulaPresenceScope scope,
        CancellationToken cancellationToken = default,
        string source = "presence")
    {
        var key = BuildKey(scope);
        var entity = await context.NebulaStates.SingleOrDefaultAsync(
            state => state.StateKey == key,
            cancellationToken);
        if (entity is not null)
        {
            context.NebulaStates.Remove(entity);
            AddAudit(source);
            await TrimAuditAsync(cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task DeleteAllAsync(
        CancellationToken cancellationToken = default,
        string source = "presence")
    {
        var entities = await context.NebulaStates
            .Where(state => state.StateKey.StartsWith(PresencePrefix))
            .ToListAsync(cancellationToken);
        if (entities.Count == 0)
        {
            return;
        }

        context.NebulaStates.RemoveRange(entities);
        AddAudit(source);
        await TrimAuditAsync(cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
    }

    private async Task<NebulaStateEntity> GetOrCreateAsync(
        NebulaPresenceScope scope,
        CancellationToken cancellationToken)
    {
        var key = BuildKey(scope);
        var entity = await context.NebulaStates.SingleOrDefaultAsync(
            state => state.StateKey == key,
            cancellationToken);
        if (entity is not null)
        {
            return entity;
        }

        entity = new NebulaStateEntity { StateKey = key };
        context.NebulaStates.Add(entity);
        return entity;
    }

    private static NebulaPresenceRecord? Deserialize(string? json) =>
        string.IsNullOrWhiteSpace(json)
            ? null
            : JsonSerializer.Deserialize<NebulaPresenceRecord>(json, JsonOptions);

    private static string BuildKey(NebulaPresenceScope scope) =>
        PresencePrefix + scope.Normalized().ToStorageKey();

    private void AddAudit(string source)
    {
        context.NebulaStateAudit.Add(new NebulaStateAuditEntity
        {
            Id = Guid.NewGuid(),
            Kind = (int)NebulaLifeEventKind.PresenceChanged,
            OccurredAt = DateTimeOffset.UtcNow,
            Source = NormalizeSource(source)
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
        if (excessIds.Count == 0)
        {
            return;
        }

        var excess = await context.NebulaStateAudit
            .Where(entry => excessIds.Contains(entry.Id))
            .ToListAsync(cancellationToken);
        context.NebulaStateAudit.RemoveRange(excess);
    }
}
