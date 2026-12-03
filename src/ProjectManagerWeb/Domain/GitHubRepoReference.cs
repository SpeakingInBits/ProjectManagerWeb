using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace ProjectManagerWeb.Domain;

/// <summary>
/// An "owner/name" pair identifying a GitHub repository.
/// </summary>
public sealed partial record GitHubRepoReference(string Owner, string Name)
{
    // Owner: 1-39 letters, digits or single hyphens. Repo: letters, digits, '.', '_' or '-'.
    [GeneratedRegex(@"^(?<owner>[A-Za-z0-9](?:[A-Za-z0-9-]{0,37}[A-Za-z0-9])?)/(?<repo>[A-Za-z0-9._-]{1,100})$")]
    private static partial Regex OwnerRepoPattern();

    /// <summary>
    /// Accepts "owner/repo", "https://github.com/owner/repo", "github.com/owner/repo"
    /// and the same with a trailing ".git" or "/".
    /// </summary>
    public static bool TryParse(string? input, [NotNullWhen(true)] out GitHubRepoReference? reference)
    {
        reference = null;

        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        var value = input.Trim();

        foreach (var prefix in new[] { "https://github.com/", "http://github.com/", "https://www.github.com/", "github.com/" })
        {
            if (value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                value = value[prefix.Length..];
                break;
            }
        }

        value = value.TrimEnd('/');
        if (value.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
        {
            value = value[..^4];
        }

        var match = OwnerRepoPattern().Match(value);
        if (!match.Success)
        {
            return false;
        }

        var repo = match.Groups["repo"].Value;
        if (repo is "." or "..")
        {
            return false;
        }

        reference = new GitHubRepoReference(match.Groups["owner"].Value, repo);
        return true;
    }

    public override string ToString() => $"{Owner}/{Name}";
}
