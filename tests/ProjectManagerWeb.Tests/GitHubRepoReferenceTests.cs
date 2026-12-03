using ProjectManagerWeb.Domain;

namespace ProjectManagerWeb.Tests;

public class GitHubRepoReferenceTests
{
    [Theory]
    [InlineData("SpeakingInBits/ProjectManagerWeb")]
    [InlineData("  SpeakingInBits/ProjectManagerWeb  ")]
    [InlineData("https://github.com/SpeakingInBits/ProjectManagerWeb")]
    [InlineData("https://github.com/SpeakingInBits/ProjectManagerWeb/")]
    [InlineData("https://github.com/SpeakingInBits/ProjectManagerWeb.git")]
    [InlineData("github.com/SpeakingInBits/ProjectManagerWeb")]
    [InlineData("HTTPS://GITHUB.COM/SpeakingInBits/ProjectManagerWeb")]
    public void Parses_owner_and_repo(string input)
    {
        Assert.True(GitHubRepoReference.TryParse(input, out var reference));
        Assert.Equal("SpeakingInBits", reference.Owner);
        Assert.Equal("ProjectManagerWeb", reference.Name);
    }

    [Fact]
    public void Keeps_dots_underscores_and_hyphens_in_repo_names()
    {
        Assert.True(GitHubRepoReference.TryParse("some-owner/my_repo.github.io", out var reference));
        Assert.Equal("my_repo.github.io", reference.Name);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("justaname")]
    [InlineData("owner/repo/extra")]
    [InlineData("-owner/repo")]
    [InlineData("owner-/repo")]
    [InlineData("owner/..")]
    [InlineData("owner/re po")]
    [InlineData("https://gitlab.com/owner/repo")]
    [InlineData("a234567890123456789012345678901234567890/repo")] // 40-character owner
    public void Rejects_invalid_input(string? input)
    {
        Assert.False(GitHubRepoReference.TryParse(input, out _));
    }
}
