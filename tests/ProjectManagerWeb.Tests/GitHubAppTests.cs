using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ProjectManagerWeb.Domain;
using ProjectManagerWeb.GitHub;
using ProjectManagerWeb.Tests.Integration;

namespace ProjectManagerWeb.Tests;

public class GitHubAppJwtTests
{
    [Fact]
    public void Jwt_is_signed_by_the_private_key_with_client_id_as_issuer()
    {
        using var key = RSA.Create(2048);
        var now = new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

        var jwt = GitHubAppJwt.Create("Iv23testclient", key, now);

        var parts = jwt.Split('.');
        Assert.Equal(3, parts.Length);

        using var header = JsonDocument.Parse(Base64Url.DecodeFromChars(parts[0]));
        Assert.Equal("RS256", header.RootElement.GetProperty("alg").GetString());

        using var payload = JsonDocument.Parse(Base64Url.DecodeFromChars(parts[1]));
        Assert.Equal("Iv23testclient", payload.RootElement.GetProperty("iss").GetString());
        var iat = payload.RootElement.GetProperty("iat").GetInt64();
        var exp = payload.RootElement.GetProperty("exp").GetInt64();
        Assert.True(iat < now.ToUnixTimeSeconds(), "iat is backdated for clock drift");
        Assert.True(exp - iat <= 600, "GitHub accepts at most 10 minutes");

        var signed = Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}");
        Assert.True(key.VerifyData(signed, Base64Url.DecodeFromChars(parts[2]), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
    }
}

public class RepoQueryTests
{
    private static readonly GitHubRepoReference Sample = new("SpeakingInBits", "Sample");
    private static readonly GitHubRepoReference Missing = new("SpeakingInBits", "Missing");

    private static JsonDocument SingleRepoResponse(string repoJson) => JsonDocument.Parse("{\"data\":{\"r0\":" + repoJson + "}}");

    [Fact]
    public void Query_passes_repo_names_as_variables()
    {
        var (query, variables) = RepoQuery.Build([Sample, Missing]);

        Assert.Contains("r0: repository(owner: $o0, name: $n0)", query);
        Assert.Contains("r1: repository(owner: $o1, name: $n1)", query);
        Assert.DoesNotContain("Sample", query);
        Assert.Equal("SpeakingInBits", variables["o0"]);
        Assert.Equal("Sample", variables["n0"]);
        Assert.Equal("Missing", variables["n1"]);
    }

    [Fact]
    public void Parses_counts_items_and_review_requests()
    {
        var repo = FakeGitHub.Repo(openIssues: 57, openPullRequests: 3,
            FakeGitHub.Issue(7, "Crash on save"),
            FakeGitHub.PullRequest(12, "Move to net11.0", reviewerId: 1001),
            FakeGitHub.PullRequest(13, "Bump xunit", author: "dependabot"),
            FakeGitHub.PullRequest(14, "Someone else's review", reviewerId: 999, draft: true));
        using var response = SingleRepoResponse(repo.ToJsonString());

        var result = Assert.Single(RepoQuery.Parse(response, [Sample], [1001]));

        Assert.Null(result.Error);
        var data = result.Data!;
        Assert.Equal(57, data.OpenIssueCount);
        Assert.Equal(3, data.OpenPullRequestCount);
        Assert.Equal("main", data.DefaultBranch);
        Assert.False(data.IsArchived);

        var issue = Assert.Single(data.Items, i => i.Kind == RepoItemKind.Issue);
        Assert.Equal("Crash on save", issue.Title);

        var pulls = data.Items.Where(i => i.Kind == RepoItemKind.PullRequest).ToDictionary(i => i.Number);
        Assert.True(pulls[12].ReviewRequestedFromOwner);
        Assert.False(pulls[13].ReviewRequestedFromOwner); // team request, no user ID
        Assert.False(pulls[14].ReviewRequestedFromOwner); // requested from someone else
        Assert.True(pulls[14].IsDraft);
        Assert.True(RepoQuery.IsDependabot(pulls[13].Author));
    }

    [Fact]
    public void Repo_the_app_cannot_see_becomes_an_error_without_failing_the_batch()
    {
        var repo = FakeGitHub.Repo(1, 0, FakeGitHub.Issue(1, "Only issue"));
        using var response = JsonDocument.Parse($$"""
            {
              "data": { "r0": {{repo.ToJsonString()}}, "r1": null },
              "errors": [ { "type": "NOT_FOUND", "path": ["r1"], "message": "Could not resolve to a Repository" } ]
            }
            """);

        var results = RepoQuery.Parse(response, [Sample, Missing], [1001]);

        Assert.NotNull(results[0].Data);
        Assert.Null(results[1].Data);
        Assert.Contains("can't see this repo", results[1].Error);
    }

    [Fact]
    public void Deleted_author_is_null()
    {
        var issue = FakeGitHub.Issue(3, "From a deleted account");
        issue["author"] = null;
        using var response = SingleRepoResponse(FakeGitHub.Repo(1, 0, issue).ToJsonString());

        var data = RepoQuery.Parse(response, [Sample], []).Single().Data!;

        Assert.Null(data.Items.Single().Author);
    }
}

public class RelativeTimeTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(20, "just now")]
    [InlineData(5 * 60, "5 min ago")]
    [InlineData(3 * 3600, "3 h ago")]
    [InlineData(26 * 3600, "1 day ago")]
    [InlineData(12 * 86400, "12 days ago")]
    public void Describes_elapsed_time(int secondsAgo, string expected)
    {
        Assert.Equal(expected, RelativeTime.Describe(Now.AddSeconds(-secondsAgo), Now));
    }
}

public class GitHubAppOptionsValidatorTests
{
    [Fact]
    public void Sync_is_optional()
    {
        Assert.True(new GitHubAppOptionsValidator().Validate(null, new GitHubAppOptions()).Succeeded);
    }

    [Fact]
    public void Accepts_a_pem_key_including_one_stored_on_one_line()
    {
        using var key = RSA.Create(2048);
        var pem = key.ExportRSAPrivateKeyPem();

        Assert.True(new GitHubAppOptionsValidator().Validate(null, new GitHubAppOptions { PrivateKey = pem }).Succeeded);
        Assert.True(new GitHubAppOptionsValidator().Validate(null, new GitHubAppOptions { PrivateKey = pem.Replace("\n", "\\n") }).Succeeded);
    }

    [Fact]
    public void Rejects_a_key_that_is_not_pem()
    {
        var result = new GitHubAppOptionsValidator().Validate(null, new GitHubAppOptions { PrivateKey = "not a key" });

        Assert.True(result.Failed);
        Assert.Contains("docs/setup.md", result.FailureMessage);
    }

    [Fact]
    public void Rejects_a_missing_key_file()
    {
        var result = new GitHubAppOptionsValidator().Validate(null, new GitHubAppOptions { PrivateKeyPath = @"C:\nowhere\missing.pem" });

        Assert.True(result.Failed);
        Assert.Contains("doesn't exist", result.FailureMessage);
    }
}
