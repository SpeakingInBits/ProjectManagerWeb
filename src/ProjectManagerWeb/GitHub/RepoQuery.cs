using System.Text;
using System.Text.Json;
using ProjectManagerWeb.Domain;

namespace ProjectManagerWeb.GitHub;

public enum RepoItemKind
{
    Issue,
    PullRequest,
}

public sealed record RepoItemData(
    RepoItemKind Kind,
    int Number,
    string Title,
    string Url,
    string? Author,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    bool IsDraft,
    bool ReviewRequestedFromOwner);

public sealed record RepoData(
    int OpenIssueCount,
    int OpenPullRequestCount,
    string? DefaultBranch,
    DateTimeOffset? PushedAt,
    bool IsArchived,
    IReadOnlyList<RepoItemData> Items);

/// <summary>Either the repo's data or the reason it couldn't be read.</summary>
public sealed record RepoResult(GitHubRepoReference Repo, RepoData? Data, string? Error);

/// <summary>
/// Builds one GraphQL query for several repos (one aliased field per repo) and reads the
/// response. Repo names travel as GraphQL variables, never spliced into the query text.
/// </summary>
public static class RepoQuery
{
    /// <summary>Repos per GraphQL request.</summary>
    public const int BatchSize = 10;

    /// <summary>How many of the most recently updated open issues are kept per repo.</summary>
    public const int IssuesKept = 20;

    /// <summary>How many open pull requests are kept per repo.</summary>
    public const int PullRequestsKept = 50;

    public static (string Query, Dictionary<string, string> Variables) Build(IReadOnlyList<GitHubRepoReference> repos)
    {
        var parameters = new StringBuilder();
        var fields = new StringBuilder();
        var variables = new Dictionary<string, string>();

        for (var i = 0; i < repos.Count; i++)
        {
            parameters.Append($"$o{i}: String!, $n{i}: String!, ");
            variables[$"o{i}"] = repos[i].Owner;
            variables[$"n{i}"] = repos[i].Name;
            fields.Append($"  r{i}: repository(owner: $o{i}, name: $n{i}) {{ ...repo }}\n");
        }

        var query = $$"""
            query({{parameters.ToString().TrimEnd(' ', ',')}}) {
            {{fields}}
            }

            fragment repo on Repository {
              isArchived
              pushedAt
              defaultBranchRef { name }
              issues(states: OPEN, first: {{IssuesKept}}, orderBy: {field: UPDATED_AT, direction: DESC}) {
                totalCount
                nodes { number title url createdAt updatedAt author { login } }
              }
              pullRequests(states: OPEN, first: {{PullRequestsKept}}, orderBy: {field: UPDATED_AT, direction: DESC}) {
                totalCount
                nodes {
                  number title url createdAt updatedAt isDraft author { login }
                  reviewRequests(first: 10) { nodes { requestedReviewer { ... on User { databaseId } } } }
                }
              }
            }
            """;

        return (query, variables);
    }

    /// <summary>
    /// Reads a response to <see cref="Build"/>. A repo the app can't see comes back as null
    /// with a NOT_FOUND error; that becomes a per-repo error rather than failing the batch.
    /// </summary>
    public static IReadOnlyList<RepoResult> Parse(
        JsonDocument response,
        IReadOnlyList<GitHubRepoReference> repos,
        IReadOnlyCollection<long> ownerUserIds)
    {
        var root = response.RootElement;
        var errorsByAlias = ReadErrors(root);
        root.TryGetProperty("data", out var data);

        var results = new List<RepoResult>(repos.Count);
        for (var i = 0; i < repos.Count; i++)
        {
            var alias = $"r{i}";
            if (data.ValueKind == JsonValueKind.Object
                && data.TryGetProperty(alias, out var repo)
                && repo.ValueKind == JsonValueKind.Object)
            {
                results.Add(new RepoResult(repos[i], ReadRepo(repo, ownerUserIds), null));
                continue;
            }

            var error = errorsByAlias.GetValueOrDefault(alias) ?? errorsByAlias.GetValueOrDefault("") ?? "GitHub returned no data for this repo.";
            results.Add(new RepoResult(repos[i], null, error));
        }

        return results;
    }

    private static RepoData ReadRepo(JsonElement repo, IReadOnlyCollection<long> ownerUserIds)
    {
        var issues = repo.GetProperty("issues");
        var pulls = repo.GetProperty("pullRequests");
        var items = new List<RepoItemData>();

        foreach (var node in issues.GetProperty("nodes").EnumerateArray())
        {
            items.Add(ReadItem(RepoItemKind.Issue, node, isDraft: false, reviewRequested: false));
        }

        foreach (var node in pulls.GetProperty("nodes").EnumerateArray())
        {
            var reviewRequested = node.GetProperty("reviewRequests").GetProperty("nodes").EnumerateArray()
                .Any(r => r.TryGetProperty("requestedReviewer", out var reviewer)
                    && reviewer.ValueKind == JsonValueKind.Object
                    && reviewer.TryGetProperty("databaseId", out var id)
                    && id.TryGetInt64(out var userId)
                    && ownerUserIds.Contains(userId));

            items.Add(ReadItem(RepoItemKind.PullRequest, node, node.GetProperty("isDraft").GetBoolean(), reviewRequested));
        }

        return new RepoData(
            OpenIssueCount: issues.GetProperty("totalCount").GetInt32(),
            OpenPullRequestCount: pulls.GetProperty("totalCount").GetInt32(),
            DefaultBranch: repo.TryGetProperty("defaultBranchRef", out var branch) && branch.ValueKind == JsonValueKind.Object
                ? branch.GetProperty("name").GetString()
                : null,
            PushedAt: repo.TryGetProperty("pushedAt", out var pushed) && pushed.ValueKind == JsonValueKind.String
                ? pushed.GetDateTimeOffset()
                : null,
            IsArchived: repo.GetProperty("isArchived").GetBoolean(),
            Items: items);
    }

    private static RepoItemData ReadItem(RepoItemKind kind, JsonElement node, bool isDraft, bool reviewRequested) => new(
        kind,
        node.GetProperty("number").GetInt32(),
        node.GetProperty("title").GetString() ?? "",
        node.GetProperty("url").GetString() ?? "",
        // Deleted accounts come back as a null author.
        node.TryGetProperty("author", out var author) && author.ValueKind == JsonValueKind.Object
            ? author.GetProperty("login").GetString()
            : null,
        node.GetProperty("createdAt").GetDateTimeOffset(),
        node.GetProperty("updatedAt").GetDateTimeOffset(),
        isDraft,
        reviewRequested);

    private static Dictionary<string, string> ReadErrors(JsonElement root)
    {
        var errors = new Dictionary<string, string>();
        if (!root.TryGetProperty("errors", out var list) || list.ValueKind != JsonValueKind.Array)
        {
            return errors;
        }

        foreach (var error in list.EnumerateArray())
        {
            var alias = error.TryGetProperty("path", out var path) && path.ValueKind == JsonValueKind.Array && path.GetArrayLength() > 0
                ? path[0].GetString() ?? ""
                : "";
            var type = error.TryGetProperty("type", out var t) ? t.GetString() : null;
            var message = error.TryGetProperty("message", out var m) ? m.GetString() : null;

            errors.TryAdd(alias, type switch
            {
                "NOT_FOUND" => "The GitHub App can't see this repo. Install the app on its owner, or add the repo to the installation.",
                "FORBIDDEN" => "The GitHub App doesn't have permission to read this repo's issues or pull requests.",
                _ => message ?? "GitHub returned an error for this repo.",
            });
        }

        return errors;
    }

    /// <summary>Dependabot's PRs come from the "dependabot" bot account ("dependabot[bot]" in REST).</summary>
    public static bool IsDependabot(string? author) =>
        author is not null && author.StartsWith("dependabot", StringComparison.OrdinalIgnoreCase);
}
