using System.Net;
using System.Text.Json;
using ProjectManagerWeb.Domain;

namespace ProjectManagerWeb.GitHub;

/// <summary>
/// Repo health as read from GitHub. A null value means "couldn't tell", and
/// <see cref="Notes"/> says why (feature not enabled, permission missing, ...),
/// so a missing setting is never mistaken for "all clear".
/// </summary>
public sealed record RepoHealthData
{
    public static readonly RepoHealthData Empty = new();

    /// <summary>Rule types that apply to the default branch (empty: none); null if unknown.</summary>
    public IReadOnlyList<string>? BranchRules { get; init; }

    public int? DependabotAlerts { get; init; }

    /// <summary>Open Dependabot alerts of critical or high severity.</summary>
    public int? DependabotSevereAlerts { get; init; }

    public int? SecretScanningAlerts { get; init; }

    public int? CodeScanningAlerts { get; init; }

    /// <summary>
    /// Combined check state of the default branch's latest commit: SUCCESS, FAILURE,
    /// ERROR, PENDING or EXPECTED; "NONE" when it has no checks; null if unknown.
    /// </summary>
    public string? CiState { get; init; }

    /// <summary>Whether .github/workflows has any workflow files; null if unknown.</summary>
    public bool? HasWorkflows { get; init; }

    public IReadOnlyList<string> Notes { get; init; } = [];
}

/// <summary>
/// Reads the REST-only parts of repo health: branch rules (rulesets), and open
/// Dependabot, secret-scanning and code-scanning alerts. Each part fails on its own:
/// a disabled feature or missing permission becomes a note, not a failed sync.
/// </summary>
public class RepoHealthReader(GitHubAppClient gitHub)
{
    /// <summary>Alert lists are counted up to this many (10 pages).</summary>
    public const int MaxCounted = 1000;

    public async Task<RepoHealthData> ReadAsync(long installationId, GitHubRepoReference repo, string? defaultBranch, RepoHealthData fromGraphQL, CancellationToken cancellationToken)
    {
        var notes = new List<string>(fromGraphQL.Notes);
        var basePath = $"repos/{Uri.EscapeDataString(repo.Owner)}/{Uri.EscapeDataString(repo.Name)}";

        IReadOnlyList<string>? rules = null;
        if (defaultBranch is null)
        {
            notes.Add("The repo has no default branch yet, so branch rules weren't checked.");
        }
        else
        {
            var response = await gitHub.GetRestAsync(installationId, $"{basePath}/rules/branches/{Uri.EscapeDataString(defaultBranch)}", cancellationToken);
            if (response.Status == HttpStatusCode.OK && response.Json is { } json)
            {
                rules = json.RootElement.EnumerateArray()
                    .Select(rule => rule.GetProperty("type").GetString() ?? "")
                    .Where(type => type.Length > 0)
                    .Distinct()
                    .Order()
                    .ToList();
            }
            else
            {
                notes.Add($"Branch rules couldn't be read ({Describe(response)}).");
            }
        }

        var dependabot = await CountAlertsAsync(installationId, $"{basePath}/dependabot/alerts?state=open&per_page=100",
            alert => alert.TryGetProperty("security_advisory", out var advisory)
                && advisory.TryGetProperty("severity", out var severity)
                && severity.GetString() is "critical" or "high",
            cancellationToken);
        if (dependabot.Note is not null)
        {
            notes.Add(dependabot.Note switch
            {
                NotEnabled => "Dependabot alerts aren't enabled.",
                var other => $"Dependabot alerts couldn't be read ({other}).",
            });
        }

        var secrets = await CountAlertsAsync(installationId, $"{basePath}/secret-scanning/alerts?state=open&per_page=100", null, cancellationToken);
        if (secrets.Note is not null)
        {
            notes.Add(secrets.Note switch
            {
                NotEnabled => "Secret scanning isn't enabled.",
                var other => $"Secret scanning alerts couldn't be read ({other}).",
            });
        }

        var code = await CountAlertsAsync(installationId, $"{basePath}/code-scanning/alerts?state=open&per_page=100", null, cancellationToken);
        if (code.Note is not null)
        {
            notes.Add(code.Note switch
            {
                NotEnabled => "Code scanning isn't set up.",
                var other => $"Code scanning alerts couldn't be read ({other}).",
            });
        }

        return fromGraphQL with
        {
            BranchRules = rules,
            DependabotAlerts = dependabot.Count,
            DependabotSevereAlerts = dependabot.Severe,
            SecretScanningAlerts = secrets.Count,
            CodeScanningAlerts = code.Count,
            Notes = notes,
        };
    }

    private const string NotEnabled = "not enabled";

    private async Task<(int? Count, int? Severe, string? Note)> CountAlertsAsync(
        long installationId,
        string path,
        Func<JsonElement, bool>? isSevere,
        CancellationToken cancellationToken)
    {
        var count = 0;
        var severe = 0;
        string? next = path;

        for (var page = 0; next is not null && page < MaxCounted / 100; page++)
        {
            var response = await gitHub.GetRestAsync(installationId, next, cancellationToken);
            if (response.Status != HttpStatusCode.OK || response.Json is null)
            {
                return (null, null, IsNotEnabled(response) ? NotEnabled : Describe(response));
            }

            foreach (var alert in response.Json.RootElement.EnumerateArray())
            {
                count++;
                if (isSevere?.Invoke(alert) == true)
                {
                    severe++;
                }
            }

            response.Json.Dispose();
            next = response.NextPage;
        }

        return (count, isSevere is null ? null : severe, null);
    }

    /// <summary>
    /// GitHub answers 404 when secret scanning is off or code scanning has never run, and
    /// 403 "...disabled..." when Dependabot alerts are off. Those mean "not enabled".
    /// </summary>
    private static bool IsNotEnabled(RestResponse response) =>
        response.Status == HttpStatusCode.NotFound
        || (response.Status == HttpStatusCode.Forbidden
            && response.Message?.Contains("disabled", StringComparison.OrdinalIgnoreCase) == true);

    private static string Describe(RestResponse response) => response.Status switch
    {
        HttpStatusCode.Forbidden when response.Message?.Contains("not accessible by integration", StringComparison.OrdinalIgnoreCase) == true
            => "the GitHub App is missing the permission for it",
        _ when !string.IsNullOrWhiteSpace(response.Message) => $"GitHub said: {response.Message}",
        _ => $"GitHub returned {(int)response.Status}",
    };
}
