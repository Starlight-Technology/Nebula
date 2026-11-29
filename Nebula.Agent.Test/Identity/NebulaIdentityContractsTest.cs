using Nebula.Core.Identity;

namespace Nebula.Agent.Test.Identity;

public sealed class NebulaIdentityContractsTest
{
    [Fact]
    public void system_suggestion_must_not_enter_running_state_without_user_delegation()
    {
        var suggestion = new NebulaObjective(
            Guid.NewGuid(),
            "Explore a new library",
            NebulaObjectiveOrigin.SystemSuggestion,
            NebulaObjectiveStatus.Proposed,
            "Summarize documented tradeoffs.",
            DateTimeOffset.UtcNow);

        Assert.True(suggestion.IsValid(out _));
        Assert.False(suggestion.IsUserDelegated);
        Assert.False((suggestion with { Status = NebulaObjectiveStatus.Running }).IsValid(out _));
    }

    [Fact]
    public void consent_must_only_be_active_between_grant_and_expiry_or_revocation()
    {
        var grantedAt = DateTimeOffset.Parse("2026-11-01T10:00:00Z");
        var consent = new NebulaConsent(
            Guid.NewGuid(),
            "operator",
            "Store selected preferences",
            "user-memory:preferences",
            "operator",
            grantedAt,
            grantedAt.AddDays(30),
            null);

        Assert.True(consent.IsValid(out _));
        Assert.False(consent.IsActiveAt(grantedAt.AddDays(-1)));
        Assert.True(consent.IsActiveAt(grantedAt.AddDays(1)));
        Assert.False(consent.IsActiveAt(grantedAt.AddDays(30)));
        Assert.False((consent with { ExpiresAt = grantedAt }).IsValid(out _));
    }
}
