using System.Security.Cryptography;

using Nebula.Core.Credentials;

namespace Nebula.Services.Credentials;

/// <summary>
/// AES-256-GCM cipher for credential material. The master key must be a
/// base64-encoded 32-byte value supplied through configuration; the vault never
/// derives or logs the key.
/// </summary>
public sealed class AesGcmCredentialCipher : ICredentialCipher
{
    public const int KeySizeBytes = 32;
    private const int NonceSizeBytes = 12;
    private const int TagSizeBytes = 16;

    private readonly byte[] key;

    public AesGcmCredentialCipher(string base64Key)
    {
        if (string.IsNullOrWhiteSpace(base64Key))
        {
            throw new ArgumentException(
                "A base64 credential encryption key is required.",
                nameof(base64Key));
        }

        try
        {
            key = Convert.FromBase64String(base64Key.Trim());
        }
        catch (FormatException ex)
        {
            throw new ArgumentException(
                "The credential encryption key must be valid base64.",
                nameof(base64Key),
                ex);
        }

        if (key.Length != KeySizeBytes)
        {
            CryptographicOperations.ZeroMemory(key);
            throw new ArgumentException(
                $"The credential encryption key must be {KeySizeBytes} bytes (256 bits).",
                nameof(base64Key));
        }
    }

    public bool IsConfigured => true;

    public NebulaCredentialCiphertext Encrypt(
        ReadOnlySpan<byte> plaintext,
        ReadOnlySpan<byte> associatedData)
    {
        var nonce = RandomNumberGenerator.GetBytes(NonceSizeBytes);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[TagSizeBytes];
        using var aes = new AesGcm(key, TagSizeBytes);
        aes.Encrypt(nonce, plaintext, ciphertext, tag, associatedData);
        return new NebulaCredentialCiphertext(nonce, ciphertext, tag);
    }

    public byte[] Decrypt(
        ReadOnlySpan<byte> nonce,
        ReadOnlySpan<byte> ciphertext,
        ReadOnlySpan<byte> tag,
        ReadOnlySpan<byte> associatedData)
    {
        if (nonce.Length != NonceSizeBytes)
        {
            throw new CryptographicException("Credential nonce has an invalid size.");
        }

        if (tag.Length != TagSizeBytes)
        {
            throw new CryptographicException("Credential authentication tag has an invalid size.");
        }

        var plaintext = new byte[ciphertext.Length];
        using var aes = new AesGcm(key, TagSizeBytes);
        aes.Decrypt(nonce, ciphertext, tag, plaintext, associatedData);
        return plaintext;
    }
}

/// <summary>
/// Fail-closed cipher used when no encryption key is configured. It preserves
/// metadata operations but refuses to create or reveal secrets.
/// </summary>
public sealed class DisabledCredentialCipher : ICredentialCipher
{
    public static DisabledCredentialCipher Instance { get; } = new();

    public bool IsConfigured => false;

    public NebulaCredentialCiphertext Encrypt(
        ReadOnlySpan<byte> plaintext,
        ReadOnlySpan<byte> associatedData) =>
        throw new InvalidOperationException(
            "Credential vault is disabled. Configure Nebula:Credentials:Key or " +
            "NEBULA_CREDENTIAL_KEY with a base64-encoded 32-byte key.");

    public byte[] Decrypt(
        ReadOnlySpan<byte> nonce,
        ReadOnlySpan<byte> ciphertext,
        ReadOnlySpan<byte> tag,
        ReadOnlySpan<byte> associatedData) =>
        throw new InvalidOperationException(
            "Credential vault is disabled. Configure Nebula:Credentials:Key or " +
            "NEBULA_CREDENTIAL_KEY with a base64-encoded 32-byte key.");
}
