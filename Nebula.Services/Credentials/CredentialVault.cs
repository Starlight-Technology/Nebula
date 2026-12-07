using System.Text;

using Nebula.Core.Credentials;
using Nebula.Core.Safety;

namespace Nebula.Services.Credentials;

/// <summary>
/// Encrypts credential values at rest and exposes them only inside a mediated
/// callback. Metadata is safe for prompts/logs; plaintext never leaves this
/// service except through <see cref="NebulaCredentialLease"/>.
/// </summary>
public sealed class CredentialVault(
    ICredentialStore store,
    ICredentialCipher cipher,
    TimeProvider? timeProvider = null) : ICredentialVault
{
    private const int MaxNameLength = 128;
    private const int MaxScopeLength = 64;
    private const int MaxScopes = 32;
    private const int MaxSecretBytes = 1024 * 1024;

    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;

    public bool IsConfigured => cipher.IsConfigured;

    public async Task<NebulaCredentialMetadata> CreateAsync(
        NebulaCredentialCreateRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureConfigured();
        var userId = NormalizeUserId(request.UserId);
        var name = NormalizeName(request.Name);
        var scopes = NormalizeScopes(request.Scopes);
        ValidateSecret(request.Secret);
        var now = clock.GetUtcNow();
        ValidateExpiry(request.ExpiresAt, now);
        await EnsureNameAvailableAsync(userId, name, null, cancellationToken);

        var id = Guid.NewGuid();
        var reference = NebulaCredentialReference.Create(id);
        var associatedData = BuildAssociatedData(userId, reference);
        var encrypted = cipher.Encrypt(request.Secret.Span, associatedData);
        var record = new NebulaCredentialRecord(
            id,
            userId,
            name,
            Enum.IsDefined(request.Kind) ? request.Kind : NebulaCredentialKind.Generic,
            reference,
            scopes,
            encrypted.Nonce,
            encrypted.Ciphertext,
            encrypted.Tag,
            now,
            now,
            LastUsedAt: null,
            request.ExpiresAt);

        await store.SaveAsync(record, cancellationToken);
        return ToMetadata(record);
    }

    public async Task<IReadOnlyList<NebulaCredentialMetadata>> ListAsync(
        string userId,
        CancellationToken cancellationToken = default)
    {
        var normalizedUser = NormalizeUserId(userId);
        var records = await store.ListAsync(normalizedUser, cancellationToken);
        return records
            .OrderBy(record => record.Name, StringComparer.OrdinalIgnoreCase)
            .Select(ToMetadata)
            .ToArray();
    }

    public async Task<NebulaCredentialMetadata?> GetAsync(
        string userId,
        string reference,
        CancellationToken cancellationToken = default)
    {
        var normalizedUser = NormalizeUserId(userId);
        ValidateReference(reference);
        var record = await store.GetAsync(normalizedUser, reference, cancellationToken);
        return record is null ? null : ToMetadata(record);
    }

    public async Task<NebulaCredentialMetadata> RotateAsync(
        string userId,
        string reference,
        ReadOnlyMemory<byte> secret,
        DateTimeOffset? expiresAt = null,
        CancellationToken cancellationToken = default)
    {
        EnsureConfigured();
        var normalizedUser = NormalizeUserId(userId);
        ValidateReference(reference);
        ValidateSecret(secret);
        var now = clock.GetUtcNow();
        ValidateExpiry(expiresAt, now);
        var record = await store.GetAsync(normalizedUser, reference, cancellationToken)
            ?? throw new KeyNotFoundException(
                $"Credential '{reference}' was not found for this user.");

        var associatedData = BuildAssociatedData(normalizedUser, reference);
        var encrypted = cipher.Encrypt(secret.Span, associatedData);
        var updated = record with
        {
            Nonce = encrypted.Nonce,
            Ciphertext = encrypted.Ciphertext,
            Tag = encrypted.Tag,
            UpdatedAt = now,
            ExpiresAt = expiresAt
        };
        await store.SaveAsync(updated, cancellationToken);
        return ToMetadata(updated);
    }

    public async Task DeleteAsync(
        string userId,
        string reference,
        CancellationToken cancellationToken = default)
    {
        var normalizedUser = NormalizeUserId(userId);
        ValidateReference(reference);
        await store.DeleteAsync(normalizedUser, reference, cancellationToken);
    }

    public async Task<T> UseAsync<T>(
        string userId,
        string reference,
        Func<NebulaCredentialLease, CancellationToken, Task<T>> use,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(use);
        EnsureConfigured();
        var normalizedUser = NormalizeUserId(userId);
        ValidateReference(reference);
        var record = await store.GetAsync(normalizedUser, reference, cancellationToken)
            ?? throw new KeyNotFoundException(
                $"Credential '{reference}' was not found for this user.");
        var now = clock.GetUtcNow();
        if (record.ExpiresAt is { } expires && expires <= now)
        {
            throw new InvalidOperationException(
                $"Credential '{reference}' expired at {expires:O} and must be rotated.");
        }

        var associatedData = BuildAssociatedData(normalizedUser, reference);
        var plaintext = cipher.Decrypt(
            record.Nonce,
            record.Ciphertext,
            record.Tag,
            associatedData);
        var lease = new NebulaCredentialLease(ToMetadata(record), plaintext);
        using var redaction = RegisterForRedaction(plaintext);
        try
        {
            var result = await use(lease, cancellationToken);
            await store.TouchAsync(normalizedUser, reference, now, cancellationToken);
            return result;
        }
        finally
        {
            lease.Dispose();
        }
    }

    private void EnsureConfigured()
    {
        if (!cipher.IsConfigured)
        {
            throw new InvalidOperationException(
                "Credential vault is disabled. Configure Nebula:Credentials:Key or " +
                "NEBULA_CREDENTIAL_KEY with a base64-encoded 32-byte key.");
        }
    }

    private async Task EnsureNameAvailableAsync(
        string userId,
        string name,
        Guid? exceptId,
        CancellationToken cancellationToken)
    {
        var records = await store.ListAsync(userId, cancellationToken);
        if (records.Any(record =>
            record.Id != exceptId &&
            string.Equals(record.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException(
                $"A credential named '{name}' already exists for this user.");
        }
    }

    private static NebulaCredentialMetadata ToMetadata(NebulaCredentialRecord record) =>
        new(
            record.Id,
            record.UserId,
            record.Name,
            record.Kind,
            record.Reference,
            record.Scopes,
            record.CreatedAt,
            record.UpdatedAt,
            record.LastUsedAt,
            record.ExpiresAt);

    private static string NormalizeUserId(string? userId)
    {
        var value = userId?.Trim() ?? string.Empty;
        if (value.Length is 0 or > 128 || value.Any(char.IsControl))
        {
            throw new ArgumentException(
                "A credential requires a user id of at most 128 characters.",
                nameof(userId));
        }

        return value;
    }

    private static string NormalizeName(string? name)
    {
        var value = name?.Trim() ?? string.Empty;
        if (value.Length is 0 or > MaxNameLength || value.Any(char.IsControl))
        {
            throw new ArgumentException(
                $"A credential name must contain 1 to {MaxNameLength} visible characters.",
                nameof(name));
        }

        return value;
    }

    private static IReadOnlyList<string> NormalizeScopes(
        IReadOnlyList<string>? scopes)
    {
        if (scopes is null || scopes.Count == 0)
        {
            return [];
        }

        if (scopes.Count > MaxScopes)
        {
            throw new ArgumentException(
                $"A credential supports at most {MaxScopes} scopes.",
                nameof(scopes));
        }

        var normalized = new List<string>();
        foreach (var scope in scopes)
        {
            var value = scope?.Trim() ?? string.Empty;
            if (value.Length is 0 or > MaxScopeLength || value.Any(char.IsControl))
            {
                throw new ArgumentException(
                    $"Credential scopes must contain 1 to {MaxScopeLength} visible characters.",
                    nameof(scopes));
            }

            if (!normalized.Contains(value, StringComparer.OrdinalIgnoreCase))
            {
                normalized.Add(value);
            }
        }

        return normalized;
    }

    private static void ValidateSecret(ReadOnlyMemory<byte> secret)
    {
        if (secret.IsEmpty)
        {
            throw new ArgumentException(
                "Credential secret must not be empty.",
                nameof(secret));
        }

        if (secret.Length > MaxSecretBytes)
        {
            throw new ArgumentException(
                $"Credential secret must be at most {MaxSecretBytes} bytes.",
                nameof(secret));
        }
    }

    private static void ValidateExpiry(
        DateTimeOffset? expiresAt,
        DateTimeOffset now)
    {
        if (expiresAt is { } expires && expires <= now)
        {
            throw new ArgumentException(
                "Credential expiration must be in the future.",
                nameof(expiresAt));
        }
    }

    private static void ValidateReference(string? reference)
    {
        if (!NebulaCredentialReference.TryParse(reference, out _))
        {
            throw new ArgumentException(
                "Credential reference must use the cred://<guid> form.",
                nameof(reference));
        }
    }

    private static byte[] BuildAssociatedData(
        string userId,
        string reference) =>
        Encoding.UTF8.GetBytes($"nebula-credential\n{userId}\n{reference}");

    private static IDisposable RegisterForRedaction(ReadOnlySpan<byte> plaintext)
    {
        try
        {
            var text = new UTF8Encoding(
                encoderShouldEmitUTF8Identifier: false,
                throwOnInvalidBytes: true).GetString(plaintext);
            return SecretRedaction.RegisterDynamicSecret(text);
        }
        catch (DecoderFallbackException)
        {
            return NoopDisposable.Instance;
        }
    }

    private sealed class NoopDisposable : IDisposable
    {
        public static NoopDisposable Instance { get; } = new();

        public void Dispose()
        {
        }
    }
}
