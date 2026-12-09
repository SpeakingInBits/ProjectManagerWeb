using System.Security.Cryptography;
using Microsoft.Extensions.Options;

namespace ProjectManagerWeb.GitHub;

/// <summary>
/// Settings for reading repo data as the GitHub App. Shares the "GitHub" section with
/// sign-in. GitHub sync is optional: without a private key the app still works and
/// pages say how to turn sync on. See docs/setup.md.
/// </summary>
public class GitHubAppOptions
{
    public const string SectionName = "GitHub";

    /// <summary>Client ID of the GitHub App; also used as the JWT issuer.</summary>
    public string ClientId { get; set; } = "";

    /// <summary>The app's private key in PEM format. Secret.</summary>
    public string? PrivateKey { get; set; }

    /// <summary>Alternatively, the path of the .pem file (kept outside the repo).</summary>
    public string? PrivateKeyPath { get; set; }

    /// <summary>Cached repo data older than this is refreshed when a page shows it.</summary>
    public int RefreshAfterMinutes { get; set; } = 15;

    /// <summary>Pull requests open longer than this are flagged.</summary>
    public int StalePullRequestDays { get; set; } = 14;

    /// <summary>Active projects with no pushes for this many days are flagged as stale.</summary>
    public int StaleProjectDays { get; set; } = 180;

    /// <summary>
    /// The GitHub App's webhook secret. Secret. When set (with sync configured), GitHub's
    /// webhook deliveries refresh a repo as soon as it changes. Optional.
    /// </summary>
    public string? WebhookSecret { get; set; }

    /// <summary>Wait this long after a delivery so a burst for one push is fetched once.</summary>
    public double WebhookDelaySeconds { get; set; } = 5;

    public bool SyncConfigured => !string.IsNullOrWhiteSpace(PrivateKey) || !string.IsNullOrWhiteSpace(PrivateKeyPath);

    /// <summary>
    /// Webhooks are on when sync is configured and the secret is set. A Key Vault reference
    /// App Service couldn't resolve counts as unset, so a missing secret only turns them off.
    /// </summary>
    public bool WebhooksConfigured =>
        SyncConfigured
        && !string.IsNullOrWhiteSpace(WebhookSecret)
        && !GitHubAppOptionsValidator.IsUnresolvedKeyVaultReference(WebhookSecret);

    /// <summary>The PEM text, from PrivateKey or PrivateKeyPath. Null when sync isn't configured.</summary>
    public string? ReadPrivateKeyPem()
    {
        if (!string.IsNullOrWhiteSpace(PrivateKey))
        {
            // Allow the key to be stored on one line with literal "\n" escapes.
            return PrivateKey.Contains('\n') ? PrivateKey : PrivateKey.Replace("\\n", "\n");
        }

        return string.IsNullOrWhiteSpace(PrivateKeyPath) ? null : File.ReadAllText(PrivateKeyPath);
    }
}

public class GitHubAppOptionsValidator : IValidateOptions<GitHubAppOptions>
{
    private const string Help = "See docs/setup.md.";

    public ValidateOptionsResult Validate(string? name, GitHubAppOptions options)
    {
        if (!options.SyncConfigured)
        {
            return ValidateOptionsResult.Success;
        }

        var failures = new List<string>();

        if (!string.IsNullOrWhiteSpace(options.PrivateKey) && !string.IsNullOrWhiteSpace(options.PrivateKeyPath))
        {
            failures.Add($"Set GitHub:PrivateKey or GitHub:PrivateKeyPath, not both. {Help}");
        }
        else if (IsUnresolvedKeyVaultReference(options.PrivateKey))
        {
            failures.Add(UnresolvedKeyVaultReferenceMessage("GitHub:PrivateKey"));
        }
        else if (!string.IsNullOrWhiteSpace(options.PrivateKeyPath) && !File.Exists(options.PrivateKeyPath))
        {
            failures.Add($"GitHub:PrivateKeyPath points to a file that doesn't exist: {options.PrivateKeyPath}. {Help}");
        }
        else
        {
            try
            {
                using var rsa = RSA.Create();
                rsa.ImportFromPem(options.ReadPrivateKeyPem());
            }
            catch (Exception ex) when (ex is ArgumentException or CryptographicException)
            {
                failures.Add($"The GitHub App private key isn't a valid PEM private key. Use the .pem file GitHub downloaded. {Help}");
            }
        }

        if (options.RefreshAfterMinutes < 1)
        {
            failures.Add("GitHub:RefreshAfterMinutes must be at least 1.");
        }

        if (options.StalePullRequestDays < 1)
        {
            failures.Add("GitHub:StalePullRequestDays must be at least 1.");
        }

        if (options.WebhookDelaySeconds is < 0 or > 300)
        {
            failures.Add("GitHub:WebhookDelaySeconds must be between 0 and 300.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    /// <summary>
    /// True when App Service passed a Key Vault reference through unresolved: it does that
    /// when the secret doesn't exist yet or the app can't read it.
    /// </summary>
    public static bool IsUnresolvedKeyVaultReference(string? value) =>
        value?.TrimStart().StartsWith("@Microsoft.KeyVault(", StringComparison.OrdinalIgnoreCase) == true;

    public static string UnresolvedKeyVaultReferenceMessage(string setting) =>
        $"{setting} is a Key Vault reference App Service couldn't resolve. Check the secret exists in Key Vault, "
        + "then re-run the deployment command so App Service reads it again. See docs/deploy.md.";
}
