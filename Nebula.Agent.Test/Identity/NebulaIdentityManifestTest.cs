using System.Text.Json;
using Nebula.Core.Identity;

namespace Nebula.Agent.Test.Identity;

public sealed class NebulaIdentityManifestTest
{
    [Fact]
    public void valid_manifest_must_pass_validation()
    {
        var manifest = CreateManifest();

        Assert.True(manifest.IsValid(out var error));
        Assert.Empty(error);
    }

    [Fact]
    public void unsupported_schema_version_must_be_rejected()
    {
        var manifest = CreateManifest() with { SchemaVersion = 2 };

        Assert.False(manifest.IsValid(out var error));
        Assert.Contains("Unsupported identity schema version", error);
    }

    [Fact]
    public void unauthorized_relationship_must_be_rejected()
    {
        var manifest = CreateManifest() with
        {
            ImportantRelationships = [new AuthorizedRelationship("operator", "Primary operator", false)]
        };

        Assert.False(manifest.IsValid(out var error));
        Assert.Contains("explicitly authorized", error);
    }

    [Fact]
    public void manifest_must_roundtrip_through_json_with_version_and_presence_contract()
    {
        var manifest = CreateManifest();
        var json = JsonSerializer.Serialize(manifest);
        var restored = JsonSerializer.Deserialize<NebulaIdentityManifest>(json);

        Assert.NotNull(restored);
        Assert.Equal(json, JsonSerializer.Serialize(restored));
        Assert.Equal(NebulaPresenceStatus.WaitingForUser,
            JsonSerializer.Deserialize<NebulaPresenceStatus>(JsonSerializer.Serialize(NebulaPresenceStatus.WaitingForUser)));
    }

    private static NebulaIdentityManifest CreateManifest() => new(
        NebulaIdentityManifest.CurrentSchemaVersion,
        "Nebula",
        "Local-first digital assistant",
        "A software system whose activity is grounded in observable processes.",
        ["Be transparent"],
        ["Never infer permission from curiosity"],
        "Clear and concise",
        "pt-BR",
        [],
        [new AuthorizedRelationship("operator", "Primary operator", true)],
        DateTimeOffset.Parse("2026-11-27T12:00:00Z"));
}
