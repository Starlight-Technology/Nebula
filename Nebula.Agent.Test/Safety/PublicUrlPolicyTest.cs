using Nebula.Core.Safety;

namespace Nebula.Agent.Test.Safety;

public sealed class PublicUrlPolicyTest
{
    [Theory]
    [InlineData("http://127.0.0.1/")]
    [InlineData("http://10.0.0.1/")]
    [InlineData("http://192.168.1.1/")]
    [InlineData("http://169.254.169.254/latest/meta-data/")]
    [InlineData("http://[::1]/")]
    [InlineData("http://[fd00::1]/")]
    [InlineData("http://localhost/")]
    [InlineData("http://metadata.google.internal/")]
    [InlineData("http://service.internal/")]
    [InlineData("file:///etc/passwd")]
    public void private_and_local_urls_are_rejected(string url)
    {
        Assert.False(PublicUrlPolicy.TryValidateHttpUri(url, out _, out _));
    }

    [Theory]
    [InlineData("https://example.com/")]
    [InlineData("https://docs.example.com/path?q=1")]
    [InlineData("http://8.8.8.8/")]
    public void public_http_urls_are_allowed(string url)
    {
        Assert.True(PublicUrlPolicy.TryValidateHttpUri(url, out _, out _));
    }

    [Fact]
    public void allowlist_matches_exact_host_and_subdomains_only()
    {
        Assert.True(PublicUrlPolicy.TryValidateHttpUri(
            "https://docs.example.com/topic",
            out var allowed,
            out _));
        Assert.True(PublicUrlPolicy.IsHostAllowed(
            allowed,
            ["example.com"],
            []));
        Assert.False(PublicUrlPolicy.IsHostAllowed(
            allowed,
            ["other.com"],
            []));
        Assert.False(PublicUrlPolicy.IsHostAllowed(
            allowed,
            ["example.com"],
            ["docs.example.com"]));
    }

    [Fact]
    public async Task async_validation_rejects_private_literal_without_dns()
    {
        var result = await PublicUrlPolicy.ValidateAsync(
            "http://192.168.0.10/secret",
            [],
            [],
            CancellationToken.None);

        Assert.False(result.IsAllowed);
        Assert.Contains("private", result.Reason, StringComparison.OrdinalIgnoreCase);
    }
}
