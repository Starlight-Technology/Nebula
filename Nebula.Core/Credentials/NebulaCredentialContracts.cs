namespace Nebula.Core.Credentials;

/// <summary>
/// Classifies a credential without revealing its value. The kind is metadata
/// only; it never grants access to the secret.
/// </summary>
public enum NebulaCredentialKind
{
    Generic = 0,
    ApiKey = 1,
    Token = 2,
    UsernamePassword = 3,
    OAuth = 4
}

/// <summary>
/// Opaque, model-safe credential metadata. It contains no plaintext or
/// ciphertext and is safe to show in prompts, logs, memory and UI listings.
/// </summary>
public sealed record NebulaCredentialMetadata(
    Guid Id,
    string UserId,
    string Name,
    NebulaCredentialKind Kind,
    string Reference,
    IReadOnlyList<string> Scopes,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? LastUsedAt,
    DateTimeOffset? ExpiresAt)
{
    public bool IsExpired(DateTimeOffset now) =>
        ExpiresAt is { } expires && expires <= now;
}

/// <summary>
/// The durable credential record. Secret material is stored only as an
/// authenticated ciphertext and is never returned by the vault API.
/// </summary>
public sealed record NebulaCredentialRecord(
    Guid Id,
    string UserId,
    string Name,
    NebulaCredentialKind Kind,
    string Reference,
    IReadOnlyList<string> Scopes,
    byte[] Nonce,
    byte[] Ciphertext,
    byte[] Tag,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? LastUsedAt,
    DateTimeOffset? ExpiresAt);

/// <summary>
/// Short-lived access to a decrypted credential. The backing buffer is zeroed
/// when disposed; callers should never copy the value into prompts, logs or
/// durable memory.
/// </summary>
public sealed class NebulaCredentialLease : IDisposable
{
    private byte[]? secret;

    public NebulaCredentialLease(
        NebulaCredentialMetadata metadata,
        byte[] secret)
    {
        Metadata = metadata ?? throw new ArgumentNullException(nameof(metadata));
        this.secret = secret ?? throw new ArgumentNullException(nameof(secret));
    }

    public NebulaCredentialMetadata Metadata { get; }

    public ReadOnlyMemory<byte> Secret =>
        secret ?? throw new ObjectDisposedException(nameof(NebulaCredentialLease));

    public void Dispose()
    {
        if (secret is null)
        {
            return;
        }

        System.Security.Cryptography.CryptographicOperations.ZeroMemory(secret);
        secret = null;
    }

    public override string ToString() => $"credential {Metadata.Reference}";
}

public sealed record NebulaCredentialCreateRequest(
    string UserId,
    string Name,
    NebulaCredentialKind Kind,
    ReadOnlyMemory<byte> Secret,
    IReadOnlyList<string>? Scopes = null,
    DateTimeOffset? ExpiresAt = null);

public sealed record NebulaCredentialCiphertext(
    byte[] Nonce,
    byte[] Ciphertext,
    byte[] Tag);

/// <summary>
/// Encrypts credential plaintext with authenticated encryption. Implementations
/// must bind the ciphertext to the credential reference and user.
/// </summary>
public interface ICredentialCipher
{
    bool IsConfigured { get; }

    NebulaCredentialCiphertext Encrypt(
        ReadOnlySpan<byte> plaintext,
        ReadOnlySpan<byte> associatedData);

    byte[] Decrypt(
        ReadOnlySpan<byte> nonce,
        ReadOnlySpan<byte> ciphertext,
        ReadOnlySpan<byte> tag,
        ReadOnlySpan<byte> associatedData);
}

public interface ICredentialStore
{
    Task<NebulaCredentialRecord?> GetAsync(
        string userId,
        string reference,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NebulaCredentialRecord>> ListAsync(
        string userId,
        CancellationToken cancellationToken = default);

    Task SaveAsync(
        NebulaCredentialRecord record,
        CancellationToken cancellationToken = default);

    Task DeleteAsync(
        string userId,
        string reference,
        CancellationToken cancellationToken = default);

    Task TouchAsync(
        string userId,
        string reference,
        DateTimeOffset usedAt,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Mediated credential access. Secrets are exposed only inside
/// <see cref="UseAsync{T}"/> for the shortest possible lifetime.
/// </summary>
public interface ICredentialVault
{
    bool IsConfigured { get; }

    Task<NebulaCredentialMetadata> CreateAsync(
        NebulaCredentialCreateRequest request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NebulaCredentialMetadata>> ListAsync(
        string userId,
        CancellationToken cancellationToken = default);

    Task<NebulaCredentialMetadata?> GetAsync(
        string userId,
        string reference,
        CancellationToken cancellationToken = default);

    Task<NebulaCredentialMetadata> RotateAsync(
        string userId,
        string reference,
        ReadOnlyMemory<byte> secret,
        DateTimeOffset? expiresAt = null,
        CancellationToken cancellationToken = default);

    Task DeleteAsync(
        string userId,
        string reference,
        CancellationToken cancellationToken = default);

    Task<T> UseAsync<T>(
        string userId,
        string reference,
        Func<NebulaCredentialLease, CancellationToken, Task<T>> use,
        CancellationToken cancellationToken = default);
}

public static class NebulaCredentialReference
{
    public const string Prefix = "cred://";

    public static string Create(Guid id) => $"{Prefix}{id:N}";

    public static bool TryParse(string? reference, out Guid id)
    {
        id = Guid.Empty;
        if (string.IsNullOrWhiteSpace(reference)
            || !reference.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return Guid.TryParseExact(
            reference[Prefix.Length..],
            "N",
            out id);
    }
}

/// <summary>
/// Configuration for the encrypted local credential vault. When disabled or
/// unconfigured, the vault never accepts or returns secrets.
/// </summary>
public sealed record NebulaCredentialOptions(
    bool Enabled,
    string EncryptionKey)
{
    public bool IsConfigured =>
        Enabled && !string.IsNullOrWhiteSpace(EncryptionKey);

    public static NebulaCredentialOptions FromConfiguration(
        Func<string, string?> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        var key = read("Nebula:Credentials:Key")
            ?? read("NEBULA_CREDENTIAL_KEY")
            ?? string.Empty;
        var enabledValue =
            read("Nebula:Credentials:Enabled")
            ?? read("NEBULA_CREDENTIALS_ENABLED");
        var enabled = bool.TryParse(enabledValue, out var parsed)
            ? parsed
            : !string.IsNullOrWhiteSpace(key);
        return new NebulaCredentialOptions(enabled, key.Trim());
    }
}
