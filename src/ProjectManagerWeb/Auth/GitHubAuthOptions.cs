using Microsoft.Extensions.Options;

namespace ProjectManagerWeb.Auth;

/// <summary>
/// Settings for signing in with GitHub. Nothing here is committed with real values:
/// each person who runs the app supplies their own (user-secrets locally,
/// App Service settings / Key Vault in Azure). See docs/setup.md.
/// </summary>
public class GitHubAuthOptions
{
    public const string SectionName = "GitHub";

    /// <summary>Client ID of your GitHub App (not secret, but specific to your app).</summary>
    public string ClientId { get; set; } = "";

    /// <summary>Client secret of your GitHub App. Secret.</summary>
    public string ClientSecret { get; set; } = "";

    /// <summary>
    /// Numeric GitHub user IDs allowed to sign in. Numeric IDs never change,
    /// unlike usernames, which can be renamed and then claimed by someone else.
    /// </summary>
    public List<long> AllowedUserIds { get; set; } = [];
}

/// <summary>
/// Fails app startup with a clear message when GitHub settings are missing,
/// instead of failing later on the first sign-in.
/// </summary>
public class GitHubAuthOptionsValidator : IValidateOptions<GitHubAuthOptions>
{
    private const string Help = "See docs/setup.md.";

    public ValidateOptionsResult Validate(string? name, GitHubAuthOptions options)
    {
        var failures = new List<string>();

        if (string.IsNullOrWhiteSpace(options.ClientId))
        {
            failures.Add($"GitHub:ClientId is missing. {Help}");
        }

        if (string.IsNullOrWhiteSpace(options.ClientSecret))
        {
            failures.Add($"GitHub:ClientSecret is missing. {Help}");
        }
        else if (GitHub.GitHubAppOptionsValidator.IsUnresolvedKeyVaultReference(options.ClientSecret))
        {
            failures.Add(GitHub.GitHubAppOptionsValidator.UnresolvedKeyVaultReferenceMessage("GitHub:ClientSecret"));
        }

        if (options.AllowedUserIds.Count == 0)
        {
            failures.Add($"GitHub:AllowedUserIds is empty, so nobody could sign in. Add your numeric GitHub user ID. {Help}");
        }
        else if (options.AllowedUserIds.Any(id => id <= 0))
        {
            failures.Add($"GitHub:AllowedUserIds must contain numeric GitHub user IDs (positive numbers), not usernames. {Help}");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
