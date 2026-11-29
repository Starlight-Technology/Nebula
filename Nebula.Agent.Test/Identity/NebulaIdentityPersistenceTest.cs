using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using System.Text.Json;
using Nebula.Core.Identity;
using Nebula.Postgres.Context;
using Nebula.Services.Identity;

namespace Nebula.Agent.Test.Identity;

public sealed class NebulaIdentityPersistenceTest
{
    [Fact]
    public async Task postgres_store_must_round_trip_identity_and_presence()
    {
        await using var context = CreateContext();
        var store = new PostgresNebulaStateStore(context);
        var identity = CreateManifest();
        var now = DateTimeOffset.UtcNow;
        var presence = new NebulaPresenceState(
            NebulaPresenceStatus.Working,
            "Building the web application",
            "/workspace/nebula",
            now,
            now,
            "An operator delegated a build task.");

        await store.SaveIdentityAsync(identity);
        await store.SavePresenceAsync(presence);

        Assert.Equal(
            JsonSerializer.Serialize(identity),
            JsonSerializer.Serialize(await store.GetIdentityAsync()));
        Assert.Equal(presence, await store.GetPresenceAsync());
        Assert.Single(await context.NebulaStates.ToListAsync());
        var audit = await store.GetRecentAuditAsync();
        Assert.Equal(2, audit.Count);
    }

    [Fact]
    public async Task postgres_store_must_recover_state_and_audit_after_context_restart()
    {
        var databaseName = $"nebula-restart-{Guid.NewGuid():N}";
        var identity = CreateManifest();
        var now = DateTimeOffset.UtcNow;
        var presence = new NebulaPresenceState(
            NebulaPresenceStatus.Idle,
            null,
            "startup",
            now,
            now,
            "The operator restarted the host.");

        await using (var firstContext = CreateContext(databaseName))
        {
            var firstStore = new PostgresNebulaStateStore(firstContext);
            await firstStore.SaveIdentityAsync(identity);
            await firstStore.SavePresenceAsync(presence);
        }

        await using var restartedContext = CreateContext(databaseName);
        var restartedStore = new PostgresNebulaStateStore(restartedContext);
        Assert.Equal(JsonSerializer.Serialize(identity), JsonSerializer.Serialize(await restartedStore.GetIdentityAsync()));
        Assert.Equal(presence, await restartedStore.GetPresenceAsync());
        Assert.Equal(2, (await restartedStore.GetRecentAuditAsync()).Count);
    }

    [Fact]
    public async Task state_deletion_must_keep_only_a_non_personal_audit_marker()
    {
        await using var context = CreateContext();
        var store = new PostgresNebulaStateStore(context);
        await store.SaveIdentityAsync(CreateManifest());

        await store.DeleteIdentityAndPresenceAsync();

        Assert.Null(await store.GetIdentityAsync());
        var erased = Assert.Single(await store.GetRecentAuditAsync(), entry => entry.Kind == NebulaLifeEventKind.OperatorDataErased);
        Assert.Equal("operator", erased.Source);
    }

    [Fact]
    public async Task identity_service_must_reject_invalid_identity_before_persisting()
    {
        var store = new InMemoryNebulaStateStore();
        var service = new NebulaIdentityService(store);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.SaveIdentityAsync(CreateManifest() with { Name = " " }));

        Assert.Null(await store.GetIdentityAsync());
    }

    [Fact]
    public async Task identity_service_must_reject_activity_status_without_activity()
    {
        var store = new InMemoryNebulaStateStore();
        var service = new NebulaIdentityService(store);
        var now = DateTimeOffset.UtcNow;
        var state = new NebulaPresenceState(
            NebulaPresenceStatus.Working,
            null,
            null,
            now,
            now,
            "Task was accepted.");

        await Assert.ThrowsAsync<ArgumentException>(() => service.SavePresenceAsync(state));

        Assert.Null(await store.GetPresenceAsync());
    }

    [Fact]
    public void migration_must_generate_postgres_jsonb_tables_and_seed_the_single_state_row()
    {
        var options = new DbContextOptionsBuilder<PostgresContext>()
            .UseNpgsql("Host=localhost;Database=nebula;Username=postgres;Password=not-used")
            .Options;
        using var context = new PostgresContext(options);
        var migrator = context.GetService<IMigrator>();

        var script = migrator.GenerateScript(
            fromMigration: "20261028001432_add_sandbox_settings",
            toMigration: "20261128043000_add_nebula_procedural_memory");

        Assert.Contains("CREATE TABLE nebula_state", script);
        Assert.Contains("CREATE TABLE nebula_state_audit", script);
        Assert.Contains("jsonb", script);
        Assert.Contains("gen_random_uuid()", script);
        Assert.Contains("INSERT INTO nebula_state", script);
        Assert.Contains("CREATE TABLE nebula_episodes", script);
        Assert.Contains("IX_nebula_episodes_UserId_ConversationId_OccurredAt", script);
        Assert.Contains("CREATE TABLE nebula_semantic_memories", script);
        Assert.Contains("IX_nebula_semantic_memories_UserId_Scope_Key", script);
        Assert.Contains("CREATE TABLE nebula_procedural_memories", script);
        Assert.Contains("IX_nebula_procedural_memories_UserId_Workspace_Key", script);
    }

    private static PostgresContext CreateContext()
    {
        return CreateContext($"nebula-identity-{Guid.NewGuid():N}");
    }

    private static PostgresContext CreateContext(string databaseName)
    {
        var options = new DbContextOptionsBuilder<PostgresContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;
        return new PostgresContext(options);
    }

    private static NebulaIdentityManifest CreateManifest() => new(
        NebulaIdentityManifest.CurrentSchemaVersion,
        "Nebula",
        "Local-first assistant",
        "An operational system whose activity is grounded in observable work.",
        ["Be transparent"],
        ["Never infer permission"],
        "Clear and concise",
        "pt-BR",
        [],
        [],
        DateTimeOffset.UtcNow);
}
