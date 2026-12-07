using System.Text.Json;

using Microsoft.EntityFrameworkCore;

using Nebula.Core.Credentials;

namespace Nebula.Postgres.Context;

public sealed class PostgresCredentialStore(PostgresContext context)
    : ICredentialStore
{
    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web);

    public async Task<NebulaCredentialRecord?> GetAsync(
        string userId,
        string reference,
        CancellationToken cancellationToken = default)
    {
        var entity = await context.NebulaCredentials
            .AsNoTracking()
            .SingleOrDefaultAsync(
                value =>
                    value.UserId == userId &&
                    value.Reference == reference,
                cancellationToken);
        return entity is null ? null : Map(entity);
    }

    public async Task<IReadOnlyList<NebulaCredentialRecord>> ListAsync(
        string userId,
        CancellationToken cancellationToken = default)
    {
        var entities = await context.NebulaCredentials
            .AsNoTracking()
            .Where(value => value.UserId == userId)
            .OrderBy(value => value.Name)
            .ToArrayAsync(cancellationToken);
        return entities.Select(Map).ToArray();
    }

    public async Task SaveAsync(
        NebulaCredentialRecord record,
        CancellationToken cancellationToken = default)
    {
        var entity = await context.NebulaCredentials
            .SingleOrDefaultAsync(
                value => value.Id == record.Id,
                cancellationToken);
        if (entity is null)
        {
            entity = new Entities.NebulaCredentialEntity
            {
                Id = record.Id
            };
            context.NebulaCredentials.Add(entity);
        }

        entity.UserId = record.UserId;
        entity.Name = record.Name;
        entity.Kind = (int)record.Kind;
        entity.Reference = record.Reference;
        entity.ScopesJson = JsonSerializer.Serialize(record.Scopes, JsonOptions);
        entity.Nonce = record.Nonce.ToArray();
        entity.Ciphertext = record.Ciphertext.ToArray();
        entity.Tag = record.Tag.ToArray();
        entity.CreatedAt = record.CreatedAt;
        entity.UpdatedAt = record.UpdatedAt;
        entity.LastUsedAt = record.LastUsedAt;
        entity.ExpiresAt = record.ExpiresAt;

        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAsync(
        string userId,
        string reference,
        CancellationToken cancellationToken = default)
    {
        var entity = await context.NebulaCredentials
            .SingleOrDefaultAsync(
                value =>
                    value.UserId == userId &&
                    value.Reference == reference,
                cancellationToken);
        if (entity is null)
        {
            return;
        }

        context.NebulaCredentials.Remove(entity);
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task TouchAsync(
        string userId,
        string reference,
        DateTimeOffset usedAt,
        CancellationToken cancellationToken = default)
    {
        var entity = await context.NebulaCredentials
            .SingleOrDefaultAsync(
                value =>
                    value.UserId == userId &&
                    value.Reference == reference,
                cancellationToken);
        if (entity is null)
        {
            return;
        }

        entity.LastUsedAt = usedAt;
        await context.SaveChangesAsync(cancellationToken);
    }

    private static NebulaCredentialRecord Map(
        Entities.NebulaCredentialEntity entity) =>
        new(
            entity.Id,
            entity.UserId,
            entity.Name,
            Enum.IsDefined((NebulaCredentialKind)entity.Kind)
                ? (NebulaCredentialKind)entity.Kind
                : NebulaCredentialKind.Generic,
            entity.Reference,
            DeserializeScopes(entity.ScopesJson),
            entity.Nonce,
            entity.Ciphertext,
            entity.Tag,
            entity.CreatedAt,
            entity.UpdatedAt,
            entity.LastUsedAt,
            entity.ExpiresAt);

    private static IReadOnlyList<string> DeserializeScopes(string? scopesJson)
    {
        if (string.IsNullOrWhiteSpace(scopesJson))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<string[]>(scopesJson, JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
