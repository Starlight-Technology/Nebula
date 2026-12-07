using Nebula.Core.Credentials;

namespace Nebula.Services.Credentials;

public sealed class InMemoryCredentialStore : ICredentialStore
{
    private readonly object gate = new();
    private readonly Dictionary<Guid, NebulaCredentialRecord> records = [];

    public Task<NebulaCredentialRecord?> GetAsync(
        string userId,
        string reference,
        CancellationToken cancellationToken = default)
    {
        lock (gate)
        {
            var record = records.Values.SingleOrDefault(value =>
                string.Equals(value.UserId, userId, StringComparison.Ordinal) &&
                string.Equals(value.Reference, reference, StringComparison.OrdinalIgnoreCase));
            return Task.FromResult(record is null ? null : Clone(record));
        }
    }

    public Task<IReadOnlyList<NebulaCredentialRecord>> ListAsync(
        string userId,
        CancellationToken cancellationToken = default)
    {
        lock (gate)
        {
            var values = records.Values
                .Where(value => string.Equals(value.UserId, userId, StringComparison.Ordinal))
                .OrderBy(value => value.Name, StringComparer.OrdinalIgnoreCase)
                .Select(Clone)
                .ToArray();
            return Task.FromResult<IReadOnlyList<NebulaCredentialRecord>>(values);
        }
    }

    public Task SaveAsync(
        NebulaCredentialRecord record,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        lock (gate)
        {
            var duplicate = records.Values.FirstOrDefault(value =>
                value.Id != record.Id &&
                string.Equals(value.UserId, record.UserId, StringComparison.Ordinal) &&
                string.Equals(value.Name, record.Name, StringComparison.OrdinalIgnoreCase));
            if (duplicate is not null)
            {
                throw new InvalidOperationException(
                    $"A credential named '{record.Name}' already exists for this user.");
            }

            records[record.Id] = Clone(record);
        }

        return Task.CompletedTask;
    }

    public Task DeleteAsync(
        string userId,
        string reference,
        CancellationToken cancellationToken = default)
    {
        lock (gate)
        {
            var record = records.Values.SingleOrDefault(value =>
                string.Equals(value.UserId, userId, StringComparison.Ordinal) &&
                string.Equals(value.Reference, reference, StringComparison.OrdinalIgnoreCase));
            if (record is not null)
            {
                records.Remove(record.Id);
            }
        }

        return Task.CompletedTask;
    }

    public Task TouchAsync(
        string userId,
        string reference,
        DateTimeOffset usedAt,
        CancellationToken cancellationToken = default)
    {
        lock (gate)
        {
            var record = records.Values.SingleOrDefault(value =>
                string.Equals(value.UserId, userId, StringComparison.Ordinal) &&
                string.Equals(value.Reference, reference, StringComparison.OrdinalIgnoreCase));
            if (record is not null)
            {
                records[record.Id] = record with { LastUsedAt = usedAt };
            }
        }

        return Task.CompletedTask;
    }

    private static NebulaCredentialRecord Clone(NebulaCredentialRecord record) =>
        record with
        {
            Scopes = record.Scopes.ToArray(),
            Nonce = record.Nonce.ToArray(),
            Ciphertext = record.Ciphertext.ToArray(),
            Tag = record.Tag.ToArray()
        };
}
