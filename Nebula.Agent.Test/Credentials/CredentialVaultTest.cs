using System.Security.Cryptography;
using System.Text;

using Microsoft.EntityFrameworkCore;

using Nebula.Core.Credentials;
using Nebula.Core.Safety;
using Nebula.Postgres.Context;
using Nebula.Services.Credentials;

namespace Nebula.Agent.Test.Credentials;

public sealed class CredentialVaultTest
{
    private const string SecretText = "super-secret-value";

    [Fact]
    public async Task create_list_use_and_forget_never_exposes_plaintext_metadata()
    {
        var store = new InMemoryCredentialStore();
        var vault = CreateVault(store);
        var metadata = await vault.CreateAsync(new NebulaCredentialCreateRequest(
            "user-1",
            "deploy-token",
            NebulaCredentialKind.Token,
            Encoding.UTF8.GetBytes(SecretText),
            ["deploy"]));

        Assert.StartsWith(NebulaCredentialReference.Prefix, metadata.Reference);
        Assert.DoesNotContain(SecretText, metadata.ToString(), StringComparison.Ordinal);
        Assert.StartsWith(NebulaCredentialReference.Prefix, metadata.Reference);
        Assert.Equal(["deploy"], metadata.Scopes);

        var listed = await vault.ListAsync("user-1");
        Assert.Single(listed);
        Assert.DoesNotContain(SecretText, listed[0].ToString(), StringComparison.Ordinal);

        NebulaCredentialLease? captured = null;
        var observed = await vault.UseAsync(
            "user-1",
            metadata.Reference,
            (lease, _) =>
            {
                captured = lease;
                Assert.Equal(SecretText, Encoding.UTF8.GetString(lease.Secret.Span));
                Assert.Equal("***", SecretRedaction.Apply(SecretText));
                Assert.Equal(
                    "Authorization: Bearer ***",
                    SecretRedaction.Apply($"Authorization: Bearer {SecretText}"));
                return Task.FromResult(42);
            });

        Assert.Equal(42, observed);
        Assert.NotNull(captured);
        Assert.Throws<ObjectDisposedException>(() => _ = captured!.Secret);
        Assert.Equal(SecretText, SecretRedaction.Apply(SecretText));

        await vault.DeleteAsync("user-1", metadata.Reference);
        Assert.Empty(await vault.ListAsync("user-1"));
    }

    [Fact]
    public async Task rotate_replaces_the_secret_and_rejects_the_old_value()
    {
        var store = new InMemoryCredentialStore();
        var vault = CreateVault(store);
        var created = await vault.CreateAsync(new NebulaCredentialCreateRequest(
            "user-1",
            "api-key",
            NebulaCredentialKind.ApiKey,
            Encoding.UTF8.GetBytes(SecretText)));

        var rotated = await vault.RotateAsync(
            "user-1",
            created.Reference,
            Encoding.UTF8.GetBytes("another-secret-value"));

        Assert.Equal(created.Id, rotated.Id);
        Assert.Equal(created.Reference, rotated.Reference);
        Assert.True(rotated.UpdatedAt >= created.UpdatedAt);

        var value = await vault.UseAsync(
            "user-1",
            created.Reference,
            (lease, _) => Task.FromResult(
                Encoding.UTF8.GetString(lease.Secret.Span)));
        Assert.Equal("another-secret-value", value);
    }

    [Fact]
    public async Task validation_rejects_duplicates_empty_secrets_and_expired_use()
    {
        var store = new InMemoryCredentialStore();
        var vault = CreateVault(store);
        await vault.CreateAsync(new NebulaCredentialCreateRequest(
            "user-1",
            "duplicate",
            NebulaCredentialKind.Generic,
            Encoding.UTF8.GetBytes(SecretText)));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            vault.CreateAsync(new NebulaCredentialCreateRequest(
                "user-1",
                "DUPLICATE",
                NebulaCredentialKind.Generic,
                Encoding.UTF8.GetBytes(SecretText))));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            vault.CreateAsync(new NebulaCredentialCreateRequest(
                "user-1",
                "empty",
                NebulaCredentialKind.Generic,
                ReadOnlyMemory<byte>.Empty)));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            vault.CreateAsync(new NebulaCredentialCreateRequest(
                "user-1",
                "expired",
                NebulaCredentialKind.Generic,
                Encoding.UTF8.GetBytes(SecretText),
                ExpiresAt: DateTimeOffset.UtcNow.AddMinutes(-1))));

        var created = await vault.CreateAsync(new NebulaCredentialCreateRequest(
            "user-1",
            "already-expired",
            NebulaCredentialKind.Generic,
            Encoding.UTF8.GetBytes(SecretText),
            ExpiresAt: DateTimeOffset.UtcNow.AddMinutes(5)));
        var record = await store.GetAsync("user-1", created.Reference);
        Assert.NotNull(record);
        await store.SaveAsync(record! with
        {
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1)
        });

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            vault.UseAsync(
                "user-1",
                created.Reference,
                (_, _) => Task.FromResult(true)));
    }

    [Fact]
    public async Task disabled_vault_is_fail_closed_but_keeps_metadata_operations_readable()
    {
        var store = new InMemoryCredentialStore();
        var vault = new CredentialVault(
            store,
            DisabledCredentialCipher.Instance,
            TimeProvider.System);

        Assert.False(vault.IsConfigured);
        Assert.Empty(await vault.ListAsync("user-1"));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            vault.CreateAsync(new NebulaCredentialCreateRequest(
                "user-1",
                "blocked",
                NebulaCredentialKind.Token,
                Encoding.UTF8.GetBytes(SecretText))));
    }

    [Fact]
    public void aes_gcm_cipher_rejects_tampering_and_keeps_plaintext_out_of_ciphertext()
    {
        var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var cipher = new AesGcmCredentialCipher(key);
        var associatedData = Encoding.UTF8.GetBytes("nebula-credential\ntest");
        var plaintext = Encoding.UTF8.GetBytes(SecretText);
        var encrypted = cipher.Encrypt(plaintext, associatedData);

        Assert.NotEqual(plaintext, encrypted.Ciphertext);
        Assert.Equal(
            plaintext,
            cipher.Decrypt(
                encrypted.Nonce,
                encrypted.Ciphertext,
                encrypted.Tag,
                associatedData));

        encrypted.Ciphertext[0] ^= 0x01;
        Assert.ThrowsAny<CryptographicException>(() =>
            cipher.Decrypt(
                encrypted.Nonce,
                encrypted.Ciphertext,
                encrypted.Tag,
                associatedData));
    }

    [Fact]
    public async Task postgres_store_round_trips_metadata_and_ciphertext()
    {
        var options = new DbContextOptionsBuilder<PostgresContext>()
            .UseInMemoryDatabase($"credentials-{Guid.NewGuid():N}")
            .Options;
        await using var context = new PostgresContext(options);
        var store = new PostgresCredentialStore(context);
        var id = Guid.NewGuid();
        var record = new NebulaCredentialRecord(
            id,
            "user-1",
            "store-test",
            NebulaCredentialKind.ApiKey,
            NebulaCredentialReference.Create(id),
            ["read"],
            [1, 2, 3],
            [4, 5, 6],
            [7, 8, 9],
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow,
            LastUsedAt: null,
            ExpiresAt: null);

        await store.SaveAsync(record);
        var loaded = await store.GetAsync("user-1", record.Reference);

        Assert.NotNull(loaded);
        Assert.Equal(record.Name, loaded!.Name);
        Assert.Equal(record.Scopes, loaded.Scopes);
        Assert.Equal(record.Ciphertext, loaded.Ciphertext);

        await store.TouchAsync(
            "user-1",
            record.Reference,
            DateTimeOffset.UtcNow);
        Assert.NotNull((await store.GetAsync("user-1", record.Reference))!.LastUsedAt);

        await store.DeleteAsync("user-1", record.Reference);
        Assert.Null(await store.GetAsync("user-1", record.Reference));
    }


    [Fact]
    public async Task postgres_vault_round_trips_and_revokes_real_database()
    {
        var connectionString = Environment.GetEnvironmentVariable(
            "NEBULA_TEST_POSTGRES_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        var options = new DbContextOptionsBuilder<PostgresContext>()
            .UseNpgsql(connectionString)
            .Options;
        var userId = $"credential-integration-{Guid.NewGuid():N}";
        var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        await using var context = new PostgresContext(options);
        await context.Database.MigrateAsync();
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM nebula_credentials WHERE \"UserId\" = {userId}");

        var store = new PostgresCredentialStore(context);
        var vault = new CredentialVault(
            store,
            new AesGcmCredentialCipher(key),
            TimeProvider.System);
        var created = await vault.CreateAsync(new NebulaCredentialCreateRequest(
            userId,
            "integration",
            NebulaCredentialKind.Token,
            Encoding.UTF8.GetBytes(SecretText),
            ["integration"]));

        await using (var secondContext = new PostgresContext(options))
        {
            var secondVault = new CredentialVault(
                new PostgresCredentialStore(secondContext),
                new AesGcmCredentialCipher(key),
                TimeProvider.System);
            var listed = await secondVault.ListAsync(userId);
            var metadata = Assert.Single(listed);
            Assert.Equal(created.Reference, metadata.Reference);
            Assert.DoesNotContain(SecretText, metadata.ToString(), StringComparison.Ordinal);

            var secret = await secondVault.UseAsync(
                userId,
                metadata.Reference,
                (lease, _) => Task.FromResult(
                    Encoding.UTF8.GetString(lease.Secret.Span)));
            Assert.Equal(SecretText, secret);
            await secondVault.DeleteAsync(userId, metadata.Reference);
        }

        Assert.Empty(await vault.ListAsync(userId));
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM nebula_credentials WHERE \"UserId\" = {userId}");
    }

    private static CredentialVault CreateVault(ICredentialStore store)
    {
        var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        return new CredentialVault(
            store,
            new AesGcmCredentialCipher(key),
            TimeProvider.System);
    }
}
