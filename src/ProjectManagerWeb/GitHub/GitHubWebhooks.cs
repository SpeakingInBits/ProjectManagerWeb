using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.Extensions.Options;
using ProjectManagerWeb.Domain;

namespace ProjectManagerWeb.GitHub;

/// <summary>
/// Receives the GitHub App's webhook deliveries. Each one is checked against the shared
/// secret, and a delivery about a repo queues a refresh of the projects linked to it.
/// GitHub expects a reply within 10 seconds, so the refresh itself runs in the background.
/// </summary>
public static class GitHubWebhooks
{
    public const string Path = "/github/webhook";

    /// <summary>GitHub's own limit for a delivery.</summary>
    private const int MaxBodyBytes = 25 * 1024 * 1024;

    /// <summary>
    /// Events that change what a project page shows: issues and pull requests, new commits
    /// (and so the code scan), CI results, security alerts, and the repo itself (renamed,
    /// archived, default branch changed).
    /// </summary>
    public static readonly IReadOnlySet<string> RefreshEvents = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "push",
        "issues",
        "pull_request",
        "pull_request_review",
        "check_suite",
        "check_run",
        "status",
        "dependabot_alert",
        "secret_scanning_alert",
        "code_scanning_alert",
        "repository",
    };

    public static IEndpointRouteBuilder MapGitHubWebhook(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(Path, HandleAsync)
            .AllowAnonymous() // GitHub can't sign in; the signature is what proves it's GitHub.
            .DisableAntiforgery();
        return endpoints;
    }

    private static async Task<IResult> HandleAsync(
        HttpRequest request,
        IOptions<GitHubAppOptions> options,
        WebhookRefreshQueue queue,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        // Reply with bare status codes: re-executing the app's not-found page would send
        // GitHub to the sign-in redirect instead.
        if (request.HttpContext.Features.Get<IStatusCodePagesFeature>() is { } statusCodePages)
        {
            statusCodePages.Enabled = false;
        }

        if (!options.Value.WebhooksConfigured)
        {
            return Results.NotFound();
        }

        var logger = loggerFactory.CreateLogger(typeof(GitHubWebhooks));
        var delivery = request.Headers["X-GitHub-Delivery"].ToString();

        if (request.ContentLength > MaxBodyBytes)
        {
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        var body = await ReadBodyAsync(request, cancellationToken);
        if (body is null)
        {
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        if (!IsValidSignature(options.Value.WebhookSecret!, body, request.Headers["X-Hub-Signature-256"].ToString()))
        {
            logger.LogWarning("Rejected a GitHub webhook delivery {Delivery} with a missing or wrong signature.", delivery);
            return Results.Unauthorized();
        }

        var eventName = request.Headers["X-GitHub-Event"].ToString();
        if (eventName == "ping")
        {
            return Results.Ok("pong");
        }

        if (!RefreshEvents.Contains(eventName))
        {
            return Results.NoContent();
        }

        if (!TryReadRepository(body, out var repo))
        {
            logger.LogInformation("GitHub {Event} delivery {Delivery} names no repository; ignored.", eventName, delivery);
            return Results.NoContent();
        }

        queue.Enqueue(repo);
        logger.LogInformation("GitHub {Event} delivery {Delivery} queued a refresh of {Repo}.", eventName, delivery, repo);
        return Results.Accepted();
    }

    /// <summary>
    /// Checks GitHub's <c>X-Hub-Signature-256</c> header ("sha256=" and the hex HMAC-SHA256
    /// of the body, keyed with the webhook secret), comparing in constant time.
    /// </summary>
    public static bool IsValidSignature(string secret, ReadOnlySpan<byte> body, string? header)
    {
        const string prefix = "sha256=";
        if (string.IsNullOrEmpty(header) || !header.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        byte[] given;
        try
        {
            given = Convert.FromHexString(header.AsSpan(prefix.Length));
        }
        catch (FormatException)
        {
            return false;
        }

        var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body);
        return CryptographicOperations.FixedTimeEquals(expected, given);
    }

    /// <summary>The header value GitHub would send for this body and secret.</summary>
    public static string Sign(string secret, ReadOnlySpan<byte> body) =>
        "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body));

    private static bool TryReadRepository(byte[] body, out GitHubRepoReference repo)
    {
        repo = null!;
        try
        {
            using var json = JsonDocument.Parse(body);
            if (json.RootElement.TryGetProperty("repository", out var repository)
                && repository.ValueKind == JsonValueKind.Object
                && repository.TryGetProperty("full_name", out var fullName)
                && GitHubRepoReference.TryParse(fullName.GetString(), out var parsed))
            {
                repo = parsed;
                return true;
            }
        }
        catch (JsonException)
        {
        }

        return false;
    }

    /// <summary>The whole body, or null if it's over GitHub's limit.</summary>
    private static async Task<byte[]?> ReadBodyAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > MaxBodyBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }
}
