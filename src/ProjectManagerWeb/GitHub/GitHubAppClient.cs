using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace ProjectManagerWeb.GitHub;

public sealed record GitHubInstallation(
    long Id,
    string AccountLogin,
    string AccountType,
    string RepositorySelection,
    IReadOnlyDictionary<string, string> Permissions,
    string? SettingsUrl)
{
    /// <summary>Repository permissions sync needs, by GitHub's permission name and display name.</summary>
    public static readonly IReadOnlyList<(string Name, string Display)> SyncPermissions =
        [("issues", "Issues"), ("pull_requests", "Pull requests")];

    /// <summary>Sync permissions this installation hasn't granted (e.g. added to the app but not yet accepted).</summary>
    public IReadOnlyList<string> MissingSyncPermissions =>
        SyncPermissions.Where(p => !Permissions.ContainsKey(p.Name)).Select(p => p.Display).ToList();
}

public sealed record GitHubRepository(string Owner, string Name, string? Description, bool IsArchived, bool IsPrivate, DateTimeOffset? PushedAt);

public sealed record GitHubAppInfo(string Slug, string Name, string HtmlUrl)
{
    public string InstallUrl => $"https://github.com/apps/{Slug}/installations/new";
}

/// <summary>
/// A REST response the caller interprets: 403 and 404 are normal answers for some
/// endpoints (e.g. a feature that isn't enabled), so they are returned, not thrown.
/// </summary>
public sealed record RestResponse(HttpStatusCode Status, JsonDocument? Json, string? Message, string? NextPage);

/// <summary>A GitHub call failed in a way the user can act on; the message says how.</summary>
public class GitHubSyncException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Calls GitHub as the GitHub App: signs a JWT with the app's private key, exchanges it
/// for per-installation tokens (cached until shortly before they expire), and uses those
/// for REST and GraphQL calls. Only read access is ever requested.
/// </summary>
public class GitHubAppClient(IHttpClientFactory httpClientFactory, IOptions<GitHubAppOptions> options, TimeProvider timeProvider)
{
    public const string HttpClientName = "GitHub";

    private static readonly TimeSpan TokenRefreshMargin = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan InstallationCacheTime = TimeSpan.FromMinutes(10);

    private readonly GitHubAppOptions _options = options.Value;
    private readonly ConcurrentDictionary<long, (string Token, DateTimeOffset ExpiresAt)> _tokens = new();
    private readonly SemaphoreSlim _tokenLock = new(1, 1);
    private (IReadOnlyList<GitHubInstallation> Items, DateTimeOffset LoadedAt)? _installations;
    private RSA? _privateKey;

    public bool IsConfigured => _options.SyncConfigured;

    public async Task<GitHubAppInfo> GetAppAsync(CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "app");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", CreateJwt());
        var app = await SendAsync<AppResponse>(request, cancellationToken);
        return new GitHubAppInfo(app.Slug, app.Name, app.HtmlUrl);
    }

    public async Task<IReadOnlyList<GitHubInstallation>> GetInstallationsAsync(bool refresh = false, CancellationToken cancellationToken = default)
    {
        if (!refresh && _installations is { } cached && timeProvider.GetUtcNow() - cached.LoadedAt < InstallationCacheTime)
        {
            return cached.Items;
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, "app/installations?per_page=100");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", CreateJwt());
        var response = await SendAsync<List<InstallationResponse>>(request, cancellationToken);

        var items = response.Select(i => new GitHubInstallation(
            i.Id,
            i.Account.Login,
            i.Account.Type,
            i.RepositorySelection ?? "",
            i.Permissions ?? [],
            i.HtmlUrl)).ToList();
        _installations = (items, timeProvider.GetUtcNow());
        return items;
    }

    /// <summary>The installation that covers repos owned by this user or organization, if any.</summary>
    public async Task<GitHubInstallation?> FindInstallationAsync(string owner, CancellationToken cancellationToken = default)
    {
        var installations = await GetInstallationsAsync(cancellationToken: cancellationToken);
        var match = installations.FirstOrDefault(i => string.Equals(i.AccountLogin, owner, StringComparison.OrdinalIgnoreCase));
        if (match is not null)
        {
            return match;
        }

        // It may have been installed in the last few minutes.
        installations = await GetInstallationsAsync(refresh: true, cancellationToken);
        return installations.FirstOrDefault(i => string.Equals(i.AccountLogin, owner, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<IReadOnlyList<GitHubRepository>> GetInstallationRepositoriesAsync(long installationId, CancellationToken cancellationToken = default)
    {
        var repos = new List<GitHubRepository>();
        for (var page = 1; ; page++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"installation/repositories?per_page=100&page={page}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await GetInstallationTokenAsync(installationId, cancellationToken));
            var response = await SendAsync<InstallationRepositoriesResponse>(request, cancellationToken);

            repos.AddRange(response.Repositories.Select(r =>
                new GitHubRepository(r.Owner.Login, r.Name, r.Description, r.Archived, r.Private, r.PushedAt)));

            if (repos.Count >= response.TotalCount || response.Repositories.Count == 0)
            {
                return repos;
            }
        }
    }

    /// <summary>
    /// GET with an installation token. Bad credentials and rate limits throw (they affect
    /// every call); any other failure comes back as a status and GitHub's message.
    /// </summary>
    public async Task<RestResponse> GetRestAsync(long installationId, string pathAndQuery, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, pathAndQuery);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await GetInstallationTokenAsync(installationId, cancellationToken));

        var client = httpClientFactory.CreateClient(HttpClientName);
        using var response = await client.SendAsync(request, cancellationToken);

        if (response.IsSuccessStatusCode)
        {
            var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
            return new RestResponse(response.StatusCode, json, null, NextPageLink(response));
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var rateLimited = response.StatusCode is HttpStatusCode.TooManyRequests
            || (response.StatusCode is HttpStatusCode.Forbidden && body.Contains("rate limit", StringComparison.OrdinalIgnoreCase));
        if (response.StatusCode is HttpStatusCode.Unauthorized || rateLimited)
        {
            await ThrowIfFailedAsync(response, body, cancellationToken);
        }

        return new RestResponse(response.StatusCode, null, ReadMessage(body), null);
    }

    /// <summary>The rel="next" URL from GitHub's Link header, if there is another page.</summary>
    private static string? NextPageLink(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Link", out var values))
        {
            return null;
        }

        foreach (var part in string.Join(",", values).Split(','))
        {
            var pieces = part.Split(';');
            if (pieces.Length >= 2 && pieces[1].Trim() == "rel=\"next\"")
            {
                return pieces[0].Trim().TrimStart('<').TrimEnd('>');
            }
        }

        return null;
    }

    private static string? ReadMessage(string body)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            return json.RootElement.TryGetProperty("message", out var message) ? message.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Runs a GraphQL query with an installation token and returns the raw response.</summary>
    public async Task<JsonDocument> GraphQLAsync(long installationId, string query, IReadOnlyDictionary<string, string> variables, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "graphql")
        {
            Content = JsonContent.Create(new { query, variables }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await GetInstallationTokenAsync(installationId, cancellationToken));

        var client = httpClientFactory.CreateClient(HttpClientName);
        using var response = await client.SendAsync(request, cancellationToken);
        await ThrowIfFailedAsync(response, cancellationToken);
        return await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
    }

    private async Task<string> GetInstallationTokenAsync(long installationId, CancellationToken cancellationToken)
    {
        if (TryGetCachedToken(installationId, out var token))
        {
            return token;
        }

        await _tokenLock.WaitAsync(cancellationToken);
        try
        {
            if (TryGetCachedToken(installationId, out token))
            {
                return token;
            }

            using var request = new HttpRequestMessage(HttpMethod.Post, $"app/installations/{installationId}/access_tokens");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", CreateJwt());
            var response = await SendAsync<AccessTokenResponse>(request, cancellationToken);

            _tokens[installationId] = (response.Token, response.ExpiresAt);
            return response.Token;
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    private bool TryGetCachedToken(long installationId, out string token)
    {
        if (_tokens.TryGetValue(installationId, out var cached) && cached.ExpiresAt - timeProvider.GetUtcNow() > TokenRefreshMargin)
        {
            token = cached.Token;
            return true;
        }

        token = "";
        return false;
    }

    private string CreateJwt()
    {
        if (!IsConfigured)
        {
            throw new GitHubSyncException("GitHub sync isn't configured: set GitHub:PrivateKey or GitHub:PrivateKeyPath. See docs/setup.md.");
        }

        if (_privateKey is null)
        {
            var rsa = RSA.Create();
            rsa.ImportFromPem(_options.ReadPrivateKeyPem());
            _privateKey = rsa;
        }

        return GitHubAppJwt.Create(_options.ClientId, _privateKey, timeProvider.GetUtcNow());
    }

    private async Task<T> SendAsync<T>(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var client = httpClientFactory.CreateClient(HttpClientName);
        using var response = await client.SendAsync(request, cancellationToken);
        await ThrowIfFailedAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken)
            ?? throw new GitHubSyncException($"GitHub returned an empty response for {request.RequestUri}.");
    }

    private static async Task ThrowIfFailedAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        await ThrowIfFailedAsync(response, await response.Content.ReadAsStringAsync(cancellationToken), cancellationToken);
    }

    private static Task ThrowIfFailedAsync(HttpResponseMessage response, string body, CancellationToken cancellationToken)
    {
        var path = response.RequestMessage?.RequestUri?.AbsolutePath;

        throw response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => new GitHubSyncException(
                "GitHub rejected the app's credentials. Check GitHub:ClientId and the private key (see docs/setup.md)."),
            HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests when body.Contains("rate limit", StringComparison.OrdinalIgnoreCase) =>
                new GitHubSyncException("GitHub's rate limit was reached. Data will refresh once it resets."),
            HttpStatusCode.Forbidden => new GitHubSyncException(
                $"The GitHub App doesn't have permission for {path}. Check the app's repository permissions (see docs/setup.md)."),
            _ => new GitHubSyncException($"GitHub returned {(int)response.StatusCode} for {path}."),
        };
    }

    private sealed record AppResponse(string Slug, string Name, [property: JsonPropertyName("html_url")] string HtmlUrl);

    private sealed record InstallationResponse(
        long Id,
        AccountResponse Account,
        [property: JsonPropertyName("repository_selection")] string? RepositorySelection,
        Dictionary<string, string>? Permissions,
        [property: JsonPropertyName("html_url")] string? HtmlUrl);

    private sealed record AccountResponse(string Login, string Type);

    private sealed record AccessTokenResponse(string Token, [property: JsonPropertyName("expires_at")] DateTimeOffset ExpiresAt);

    private sealed record InstallationRepositoriesResponse(
        [property: JsonPropertyName("total_count")] int TotalCount,
        List<RepositoryResponse> Repositories);

    private sealed record RepositoryResponse(
        string Name,
        string? Description,
        bool Archived,
        bool Private,
        [property: JsonPropertyName("pushed_at")] DateTimeOffset? PushedAt,
        AccountResponse Owner);
}
