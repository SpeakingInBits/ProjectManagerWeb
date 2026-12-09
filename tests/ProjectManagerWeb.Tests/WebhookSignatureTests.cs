using System.Text;
using ProjectManagerWeb.GitHub;

namespace ProjectManagerWeb.Tests;

public class WebhookSignatureTests
{
    private const string Secret = "It's a Secret to Everybody";
    private static readonly byte[] Body = Encoding.UTF8.GetBytes("Hello, World!");

    [Fact]
    public void Matches_GitHubs_documented_example()
    {
        // From GitHub's "Validating webhook deliveries" docs.
        Assert.True(GitHubWebhooks.IsValidSignature(Secret, Body,
            "sha256=757107ea0eb2509fc211221cce984b8a37570b6d7586c22c46f4379c8b043e17"));
    }

    [Fact]
    public void Sign_produces_a_header_that_validates()
    {
        Assert.True(GitHubWebhooks.IsValidSignature(Secret, Body, GitHubWebhooks.Sign(Secret, Body)));
    }

    [Fact]
    public void Rejects_a_different_secret()
    {
        Assert.False(GitHubWebhooks.IsValidSignature(Secret, Body, GitHubWebhooks.Sign("another secret", Body)));
    }

    [Fact]
    public void Rejects_a_changed_body()
    {
        var header = GitHubWebhooks.Sign(Secret, Body);

        Assert.False(GitHubWebhooks.IsValidSignature(Secret, Encoding.UTF8.GetBytes("Hello, World?"), header));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("sha256=")]
    [InlineData("sha256=not-hex")]
    [InlineData("sha1=757107ea0eb2509fc211221cce984b8a37570b6d7586c22c46f4379c8b043e17")]
    [InlineData("757107ea0eb2509fc211221cce984b8a37570b6d7586c22c46f4379c8b043e17")]
    public void Rejects_missing_or_malformed_headers(string? header)
    {
        Assert.False(GitHubWebhooks.IsValidSignature(Secret, Body, header));
    }
}

public class WebhookOptionsTests
{
    [Theory]
    [InlineData("pem", "secret", true)]
    [InlineData("pem", null, false)]
    [InlineData("pem", " ", false)]
    [InlineData(null, "secret", false)] // webhooks refresh through sync, so sync must be on
    [InlineData("pem", "@Microsoft.KeyVault(VaultName=kv;SecretName=GitHub-WebhookSecret)", false)]
    public void Webhooks_are_on_with_sync_and_a_resolved_secret(string? privateKey, string? secret, bool expected)
    {
        var options = new GitHubAppOptions { PrivateKey = privateKey, WebhookSecret = secret };

        Assert.Equal(expected, options.WebhooksConfigured);
    }
}
