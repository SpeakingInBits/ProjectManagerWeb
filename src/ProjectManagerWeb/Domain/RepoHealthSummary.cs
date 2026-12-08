using ProjectManagerWeb.Data;

namespace ProjectManagerWeb.Domain;

public enum HealthLevel
{
    Good,
    Unknown,
    Warning,
    Problem,
}

public enum HealthArea
{
    BranchProtection,
    Security,
    Ci,
}

public sealed record HealthItem(HealthArea Area, HealthLevel Level, string Text, string? Detail = null);

/// <summary>Turns a repo snapshot into the health items the pages show.</summary>
public static class RepoHealthSummary
{
    private static readonly Dictionary<string, string> RuleNames = new()
    {
        ["pull_request"] = "PR required",
        ["required_status_checks"] = "status checks required",
        ["non_fast_forward"] = "force pushes blocked",
        ["deletion"] = "deletion blocked",
        ["required_linear_history"] = "linear history",
        ["required_signatures"] = "signed commits",
        ["required_deployments"] = "deployments required",
        ["merge_queue"] = "merge queue",
        ["code_scanning"] = "code scanning required",
        ["creation"] = "creation restricted",
        ["update"] = "updates restricted",
    };

    public static string RuleName(string type) =>
        RuleNames.TryGetValue(type, out var name) ? name : type.Replace('_', ' ');

    public static IReadOnlyList<HealthItem> For(RepoSnapshot snapshot) =>
    [
        BranchProtection(snapshot),
        Security(snapshot),
        Ci(snapshot),
    ];

    public static HealthItem BranchProtection(RepoSnapshot snapshot)
    {
        var branch = snapshot.DefaultBranch ?? "the default branch";
        return snapshot.BranchRuleList switch
        {
            null => new(HealthArea.BranchProtection, HealthLevel.Unknown, "Branch rules unknown"),
            [] => new(HealthArea.BranchProtection, HealthLevel.Warning, $"No ruleset protects {branch}",
                "Classic branch protection settings aren't checked; rulesets are."),
            var rules => new(HealthArea.BranchProtection,
                // Without a PR requirement, anyone with write access can push straight to the branch.
                rules.Contains("pull_request") ? HealthLevel.Good : HealthLevel.Warning,
                $"{branch}: {string.Join(", ", rules.Select(RuleName))}"),
        };
    }

    public static HealthItem Security(RepoSnapshot snapshot)
    {
        var parts = new List<string>();
        if (snapshot.DependabotAlerts is > 0)
        {
            parts.Add(snapshot.DependabotSevereAlerts is > 0
                ? $"{snapshot.DependabotAlerts} Dependabot ({snapshot.DependabotSevereAlerts} critical/high)"
                : $"{snapshot.DependabotAlerts} Dependabot");
        }
        if (snapshot.SecretScanningAlerts is > 0)
        {
            parts.Add($"{snapshot.SecretScanningAlerts} secret scanning");
        }
        if (snapshot.CodeScanningAlerts is > 0)
        {
            parts.Add($"{snapshot.CodeScanningAlerts} code scanning");
        }

        var total = TotalAlerts(snapshot);
        if (total > 0)
        {
            return new(HealthArea.Security, HealthLevel.Problem,
                total == 1 ? "1 open security alert" : $"{total} open security alerts",
                string.Join(", ", parts));
        }

        var checkedCount = new[] { snapshot.DependabotAlerts, snapshot.SecretScanningAlerts, snapshot.CodeScanningAlerts }.Count(c => c is not null);
        return checkedCount == 0
            ? new(HealthArea.Security, HealthLevel.Unknown, "Security alerts not available")
            : new(HealthArea.Security, HealthLevel.Good, "No open security alerts",
                checkedCount < 3 ? "Some alert types aren't enabled; see the notes." : null);
    }

    public static int TotalAlerts(RepoSnapshot snapshot) =>
        (snapshot.DependabotAlerts ?? 0) + (snapshot.SecretScanningAlerts ?? 0) + (snapshot.CodeScanningAlerts ?? 0);

    public static HealthItem Ci(RepoSnapshot snapshot)
    {
        var branch = snapshot.DefaultBranch ?? "the default branch";
        return snapshot.CiState switch
        {
            "SUCCESS" => new(HealthArea.Ci, HealthLevel.Good, $"CI passing on {branch}"),
            "FAILURE" or "ERROR" => new(HealthArea.Ci, HealthLevel.Problem, $"CI failing on {branch}"),
            "PENDING" => new(HealthArea.Ci, HealthLevel.Warning, $"CI running on {branch}"),
            "EXPECTED" => new(HealthArea.Ci, HealthLevel.Warning, $"CI waiting for checks on {branch}"),
            "NONE" when snapshot.HasWorkflows == false => new(HealthArea.Ci, HealthLevel.Warning, "No CI workflows"),
            "NONE" => new(HealthArea.Ci, HealthLevel.Warning, $"No CI ran on the latest commit to {branch}"),
            _ => new(HealthArea.Ci, HealthLevel.Unknown, "CI status unknown"),
        };
    }

    public static string BadgeClass(HealthLevel level) => level switch
    {
        HealthLevel.Good => "text-bg-success",
        HealthLevel.Warning => "text-bg-warning",
        HealthLevel.Problem => "text-bg-danger",
        _ => "text-bg-light border",
    };
}
