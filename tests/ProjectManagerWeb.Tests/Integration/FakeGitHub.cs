using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ProjectManagerWeb.Tests.Integration;

/// <summary>
/// Stands in for api.github.com: the GitHub App endpoints the app calls, and a GraphQL
/// endpoint that answers repository(owner, name) fields from <see cref="Repos"/>.
/// Unknown repos come back as null with a NOT_FOUND error, like the real API.
/// </summary>
public class FakeGitHub : HttpMessageHandler
{
    public const string InstallationOwner = "SpeakingInBits";
    public const long InstallationId = 1;
    public const string InstallationToken = "test-installation-token";

    /// <summary>GraphQL repository objects by "owner/name" (case-insensitive).</summary>
    public ConcurrentDictionary<string, JsonObject> Repos { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// REST responses for repo endpoints, by path and query (e.g.
    /// "/repos/o/r/dependabot/alerts?state=open&amp;per_page=100"). Unlisted /repos paths get 404.
    /// </summary>
    public ConcurrentDictionary<string, RestReply> Rest { get; } = new(StringComparer.OrdinalIgnoreCase);

    public ConcurrentQueue<string> Requests { get; } = new();

    public int Count(string pathAndMethod) => Requests.Count(r => r == pathAndMethod);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        Requests.Enqueue($"{request.Method} {path}");
        var auth = request.Headers.Authorization;

        if (path.StartsWith("/app"))
        {
            // App endpoints take the app's JWT: three base64url parts.
            if (auth?.Scheme != "Bearer" || auth.Parameter?.Split('.').Length != 3)
            {
                return Json(HttpStatusCode.Unauthorized, new JsonObject { ["message"] = "A JSON web token could not be decoded" });
            }

            return (request.Method.Method, path) switch
            {
                ("GET", "/app") => Json(HttpStatusCode.OK, new JsonObject
                {
                    ["slug"] = "test-project-manager",
                    ["name"] = "Test Project Manager",
                    ["html_url"] = "https://github.com/apps/test-project-manager",
                }),
                ("GET", "/app/installations") => Json(HttpStatusCode.OK, new JsonArray(new JsonObject
                {
                    ["id"] = InstallationId,
                    ["account"] = new JsonObject { ["login"] = InstallationOwner, ["type"] = "Organization" },
                    ["repository_selection"] = "all",
                    ["permissions"] = new JsonObject { ["metadata"] = "read", ["issues"] = "read", ["pull_requests"] = "read" },
                    ["html_url"] = $"https://github.com/organizations/{InstallationOwner}/settings/installations/{InstallationId}",
                })),
                ("POST", "/app/installations/1/access_tokens") => Json(HttpStatusCode.Created, new JsonObject
                {
                    ["token"] = InstallationToken,
                    ["expires_at"] = DateTimeOffset.UtcNow.AddHours(1).ToString("O"),
                }),
                _ => Json(HttpStatusCode.NotFound, new JsonObject { ["message"] = "Not Found" }),
            };
        }

        if (auth?.Parameter != InstallationToken)
        {
            return Json(HttpStatusCode.Unauthorized, new JsonObject { ["message"] = "Bad credentials" });
        }

        if (request.Method == HttpMethod.Get && path == "/installation/repositories")
        {
            var repos = new JsonArray();
            foreach (var key in Repos.Keys.Order())
            {
                var parts = key.Split('/');
                repos.Add(new JsonObject
                {
                    ["name"] = parts[1],
                    ["description"] = $"Description of {parts[1]}",
                    ["archived"] = false,
                    ["private"] = false,
                    ["pushed_at"] = "2026-12-01T10:00:00Z",
                    ["owner"] = new JsonObject { ["login"] = parts[0], ["type"] = "Organization" },
                });
            }

            return Json(HttpStatusCode.OK, new JsonObject { ["total_count"] = repos.Count, ["repositories"] = repos });
        }

        if (request.Method == HttpMethod.Get && path.StartsWith("/repos/"))
        {
            if (!Rest.TryGetValue(request.RequestUri.PathAndQuery, out var reply))
            {
                return Json(HttpStatusCode.NotFound, new JsonObject { ["message"] = "Not Found" });
            }

            var message = Json(reply.Status, reply.Body.DeepClone());
            if (reply.NextPage is not null)
            {
                message.Headers.Add("Link", $"<https://api.github.com{reply.NextPage}>; rel=\"next\", <https://api.github.com{reply.NextPage}>; rel=\"last\"");
            }
            return message;
        }

        if (request.Method == HttpMethod.Post && path == "/graphql")
        {
            var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!;
            var variables = body["variables"]!.AsObject();
            var data = new JsonObject();
            var errors = new JsonArray();

            for (var i = 0; variables.ContainsKey($"o{i}"); i++)
            {
                var key = $"{variables[$"o{i}"]}/{variables[$"n{i}"]}";
                if (Repos.TryGetValue(key, out var repo))
                {
                    data[$"r{i}"] = repo.DeepClone();
                }
                else
                {
                    data[$"r{i}"] = null;
                    errors.Add(new JsonObject
                    {
                        ["type"] = "NOT_FOUND",
                        ["path"] = new JsonArray($"r{i}"),
                        ["message"] = $"Could not resolve to a Repository with the name '{key}'.",
                    });
                }
            }

            var response = new JsonObject { ["data"] = data };
            if (errors.Count > 0)
            {
                response["errors"] = errors;
            }
            return Json(HttpStatusCode.OK, response);
        }

        return Json(HttpStatusCode.NotFound, new JsonObject { ["message"] = "Not Found" });
    }

    private static HttpResponseMessage Json(HttpStatusCode status, JsonNode body) => new(status)
    {
        Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
    };

    /// <summary>A repository object as GitHub's GraphQL API returns it for our query.</summary>
    public static JsonObject Repo(int openIssues, int openPullRequests, params JsonObject[] items) =>
        Repo(openIssues, openPullRequests, "SUCCESS", hasWorkflows: true, items);

    /// <param name="ciState">The rollup state, or null for a commit with no checks.</param>
    public static JsonObject Repo(int openIssues, int openPullRequests, string? ciState, bool hasWorkflows, params JsonObject[] items)
    {
        var issues = new JsonArray();
        var pulls = new JsonArray();
        foreach (var item in items)
        {
            (item.ContainsKey("isDraft") ? pulls : issues).Add(item);
        }

        return new JsonObject
        {
            ["isArchived"] = false,
            ["pushedAt"] = "2026-12-01T10:00:00Z",
            ["defaultBranchRef"] = new JsonObject
            {
                ["name"] = "main",
                ["target"] = new JsonObject
                {
                    ["statusCheckRollup"] = ciState is null ? null : new JsonObject { ["state"] = ciState },
                },
            },
            ["workflows"] = hasWorkflows
                ? new JsonObject { ["entries"] = new JsonArray(new JsonObject { ["name"] = "ci.yml" }) }
                : null,
            ["issues"] = new JsonObject { ["totalCount"] = openIssues, ["nodes"] = issues },
            ["pullRequests"] = new JsonObject { ["totalCount"] = openPullRequests, ["nodes"] = pulls },
        };
    }

    public static JsonObject Issue(int number, string title, string author = "someone") => new()
    {
        ["number"] = number,
        ["title"] = title,
        ["url"] = $"https://github.com/example/repo/issues/{number}",
        ["createdAt"] = "2026-11-20T09:00:00Z",
        ["updatedAt"] = "2026-11-30T09:00:00Z",
        ["author"] = new JsonObject { ["login"] = author },
    };

    public static JsonObject PullRequest(int number, string title, string author = "contributor", long? reviewerId = null, bool draft = false, string createdAt = "2026-11-25T09:00:00Z") => new()
    {
        ["number"] = number,
        ["title"] = title,
        ["url"] = $"https://github.com/example/repo/pull/{number}",
        ["createdAt"] = createdAt,
        ["updatedAt"] = "2026-11-30T09:00:00Z",
        ["isDraft"] = draft,
        ["author"] = new JsonObject { ["login"] = author },
        ["reviewRequests"] = new JsonObject
        {
            ["nodes"] = reviewerId is { } id
                ? new JsonArray(new JsonObject { ["requestedReviewer"] = new JsonObject { ["databaseId"] = id } })
                // A team review request: no databaseId on the User fragment.
                : new JsonArray(new JsonObject { ["requestedReviewer"] = new JsonObject() }),
        },
    };

    /// <summary>Dependabot alerts with the given severities, as the REST API lists them.</summary>
    public static JsonArray DependabotAlerts(params string[] severities)
    {
        var alerts = new JsonArray();
        foreach (var severity in severities)
        {
            alerts.Add(new JsonObject { ["state"] = "open", ["security_advisory"] = new JsonObject { ["severity"] = severity } });
        }
        return alerts;
    }
}

/// <summary>A canned REST reply; NextPage (path and query) adds a rel="next" Link header.</summary>
public sealed record RestReply(HttpStatusCode Status, JsonNode Body, string? NextPage = null);
