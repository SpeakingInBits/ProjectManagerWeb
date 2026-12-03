using System.Security.Claims;
using ProjectManagerWeb.Auth;

namespace ProjectManagerWeb.Tests;

public class GitHubAuthTests
{
    private static ClaimsPrincipal UserWithId(string id) =>
        new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, id), new Claim(ClaimTypes.Name, "someone")], "GitHub"));

    private static GitHubAuthOptions Allowing(params long[] ids) => new()
    {
        ClientId = "client",
        ClientSecret = "secret",
        AllowedUserIds = [.. ids],
    };

    [Fact]
    public void Allows_listed_user_id()
    {
        Assert.True(GitHubAllowList.IsAllowed(UserWithId("42"), Allowing(7, 42)));
    }

    [Fact]
    public void Rejects_unlisted_user_id()
    {
        Assert.False(GitHubAllowList.IsAllowed(UserWithId("43"), Allowing(42)));
    }

    [Fact]
    public void Rejects_user_without_numeric_id()
    {
        Assert.False(GitHubAllowList.IsAllowed(UserWithId("joe"), Allowing(42)));
        Assert.False(GitHubAllowList.IsAllowed(new ClaimsPrincipal(new ClaimsIdentity()), Allowing(42)));
        Assert.False(GitHubAllowList.IsAllowed(null, Allowing(42)));
    }

    [Fact]
    public void Validator_accepts_complete_settings()
    {
        var result = new GitHubAuthOptionsValidator().Validate(null, Allowing(42));
        Assert.True(result.Succeeded);
    }

    [Fact]
    public void Validator_names_each_missing_setting()
    {
        var result = new GitHubAuthOptionsValidator().Validate(null, new GitHubAuthOptions());

        Assert.True(result.Failed);
        var failures = result.Failures!.ToList();
        Assert.Contains(failures, f => f.Contains("GitHub:ClientId"));
        Assert.Contains(failures, f => f.Contains("GitHub:ClientSecret"));
        Assert.Contains(failures, f => f.Contains("GitHub:AllowedUserIds"));
        Assert.All(failures, f => Assert.Contains("docs/setup.md", f));
    }

    [Fact]
    public void Validator_rejects_non_positive_ids()
    {
        var result = new GitHubAuthOptionsValidator().Validate(null, Allowing(0));
        Assert.True(result.Failed);
    }

    [Theory]
    [InlineData("/", true)]
    [InlineData("/projects/3", true)]
    [InlineData("//evil.example", false)]
    [InlineData("/\\evil.example", false)]
    [InlineData("https://evil.example", false)]
    [InlineData("projects", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Login_redirect_only_allows_local_paths(string? url, bool expected)
    {
        Assert.Equal(expected, AuthSetup.IsLocalUrl(url));
    }
}
