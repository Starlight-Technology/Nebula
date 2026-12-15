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
        var key = BuildKey(record.Scope);
        var json = JsonSerializer.Serialize(record, JsonOptions);
        // Concurrent hosts may initialize the same scope. Only audit an accepted update.
        await context.Database.ExecuteSqlAsync($"""
            WITH saved AS (
                INSERT INTO nebula_state ("StateKey", "PresenceJson", "UpdatedAt", "Version")
                VALUES ({key}, CAST({json} AS jsonb), now(), gen_random_uuid())
                ON CONFLICT ("StateKey") DO UPDATE
                SET "PresenceJson" = EXCLUDED."PresenceJson",
                    "UpdatedAt" = EXCLUDED."UpdatedAt", "Version" = EXCLUDED."Version"
                WHERE nebula_state."PresenceJson" IS NULL OR
                    (nebula_state."PresenceJson"->'state'->>'changedAt')::timestamptz
                    <= (EXCLUDED."PresenceJson"->'state'->>'changedAt')::timestamptz
                RETURNING "StateKey"
            ), trimmed AS (
                DELETE FROM nebula_state_audit WHERE EXISTS (SELECT 1 FROM saved)
                AND "Id" IN (SELECT "Id" FROM nebula_state_audit ORDER BY "OccurredAt" DESC, "Id" OFFSET 499)
            )
            INSERT INTO nebula_state_audit ("Id", "Kind", "OccurredAt", "Source")
            SELECT gen_random_uuid(), {(int)NebulaLifeEventKind.PresenceChanged}, now(), {NormalizeSource(source)}
            FROM saved
            """, cancellationToken);
    }

    public async Task HeartbeatAsync(
        NebulaPresenceScope scope,
        DateTimeOffset at,
        CancellationToken cancellationToken = default)
    {
        var key = BuildKey(scope);
        var timestamp = at.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
        await context.Database.ExecuteSqlAsync($"""
            UPDATE nebula_state SET
                "PresenceJson" = jsonb_set("PresenceJson", ARRAY['state'],
                    ("PresenceJson"->'state') || jsonb_build_object(
                        'lastSeenAt', {timestamp}, 'heartbeatAt', {timestamp}, 'effectiveLastSeen', {timestamp})),
                "UpdatedAt" = now(), "Version" = gen_random_uuid()
            WHERE "StateKey" = {key}
              AND COALESCE("PresenceJson"->'state'->>'heartbeatAt',
                           "PresenceJson"->'state'->>'lastSeenAt')::timestamptz < {at.ToUniversalTime()}
            """, cancellationToken);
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
