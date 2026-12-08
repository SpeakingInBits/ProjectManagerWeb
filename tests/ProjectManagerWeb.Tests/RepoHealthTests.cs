using System.Text.Json;
using ProjectManagerWeb.Data;
using ProjectManagerWeb.Domain;
using ProjectManagerWeb.GitHub;
using ProjectManagerWeb.Tests.Integration;

namespace ProjectManagerWeb.Tests;

public class RepoQueryCiTests
{
    private static readonly GitHubRepoReference Sample = new("SpeakingInBits", "Sample");

    private static RepoHealthData ParseHealth(string responseJson) =>
        RepoQuery.Parse(JsonDocument.Parse(responseJson), [Sample], []).Single().Data!.Health;

    [Fact]
    public void Reads_ci_state_and_workflows()
    {
        var repo = FakeGitHub.Repo(0, 0, "FAILURE", hasWorkflows: true);

        var health = ParseHealth("{\"data\":{\"r0\":" + repo.ToJsonString() + "}}");

        Assert.Equal("FAILURE", health.CiState);
        Assert.True(health.HasWorkflows);
        Assert.Empty(health.Notes);
    }

    [Fact]
    public void Commit_without_checks_and_repo_without_workflows()
    {
        var repo = FakeGitHub.Repo(0, 0, ciState: null, hasWorkflows: false);

        var health = ParseHealth("{\"data\":{\"r0\":" + repo.ToJsonString() + "}}");

        Assert.Equal("NONE", health.CiState);
        Assert.False(health.HasWorkflows);
    }

    [Fact]
    public void Missing_permission_for_ci_is_unknown_with_a_note_not_a_failed_repo()
    {
        var repo = FakeGitHub.Repo(2, 0, ciState: null, hasWorkflows: true);
        var response = "{\"data\":{\"r0\":" + repo.ToJsonString() + "},\"errors\":[{\"type\":\"FORBIDDEN\"," +
            "\"path\":[\"r0\",\"defaultBranchRef\",\"target\",\"statusCheckRollup\"],\"message\":\"Resource not accessible by integration\"}]}";

        var result = RepoQuery.Parse(JsonDocument.Parse(response), [Sample], []).Single();

        Assert.Null(result.Error);
        Assert.Equal(2, result.Data!.OpenIssueCount);
        Assert.Null(result.Data.Health.CiState);
        Assert.Contains(result.Data.Health.Notes, n => n.Contains("Checks and Commit statuses"));
    }
}

public class RepoHealthSummaryTests
{
    private static RepoSnapshot Snapshot(
        string? rules = "pull_request,non_fast_forward",
        int? dependabot = 0, int? severe = 0, int? secrets = 0, int? code = 0,
        string? ci = "SUCCESS", bool? workflows = true) => new()
    {
        DefaultBranch = "main",
        BranchRules = rules,
        DependabotAlerts = dependabot,
        DependabotSevereAlerts = severe,
        SecretScanningAlerts = secrets,
        CodeScanningAlerts = code,
        CiState = ci,
        HasWorkflows = workflows,
    };

    [Fact]
    public void Healthy_repo_is_all_good()
    {
        Assert.All(RepoHealthSummary.For(Snapshot()), item => Assert.Equal(HealthLevel.Good, item.Level));
    }

    [Theory]
    [InlineData("", HealthLevel.Warning, "No ruleset protects main")]
    [InlineData("non_fast_forward", HealthLevel.Warning, "main: force pushes blocked")]
    [InlineData("pull_request,required_status_checks", HealthLevel.Good, "main: PR required, status checks required")]
    [InlineData(null, HealthLevel.Unknown, "Branch rules unknown")]
    public void Branch_protection(string? rules, HealthLevel level, string text)
    {
        var item = RepoHealthSummary.BranchProtection(Snapshot(rules: rules));

        Assert.Equal(level, item.Level);
        Assert.Equal(text, item.Text);
    }

    [Fact]
    public void Security_alerts_are_summed_with_a_breakdown()
    {
        var item = RepoHealthSummary.Security(Snapshot(dependabot: 3, severe: 1, secrets: 1, code: null));

        Assert.Equal(HealthLevel.Problem, item.Level);
        Assert.Equal("4 open security alerts", item.Text);
        Assert.Equal("3 Dependabot (1 critical/high), 1 secret scanning", item.Detail);
    }

    [Fact]
    public void No_readable_alert_type_is_unknown_not_clean()
    {
        var item = RepoHealthSummary.Security(Snapshot(dependabot: null, severe: null, secrets: null, code: null));

        Assert.Equal(HealthLevel.Unknown, item.Level);
    }

    [Theory]
    [InlineData("SUCCESS", true, HealthLevel.Good)]
    [InlineData("FAILURE", true, HealthLevel.Problem)]
    [InlineData("ERROR", true, HealthLevel.Problem)]
    [InlineData("PENDING", true, HealthLevel.Warning)]
    [InlineData("NONE", false, HealthLevel.Warning)]
    [InlineData("NONE", true, HealthLevel.Warning)]
    [InlineData(null, null, HealthLevel.Unknown)]
    public void Ci_levels(string? state, bool? workflows, HealthLevel level)
    {
        Assert.Equal(level, RepoHealthSummary.Ci(Snapshot(ci: state, workflows: workflows)).Level);
    }

    [Fact]
    public void No_workflows_says_so()
    {
        Assert.Equal("No CI workflows", RepoHealthSummary.Ci(Snapshot(ci: "NONE", workflows: false)).Text);
    }
}
