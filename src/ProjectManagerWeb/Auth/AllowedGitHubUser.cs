using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace ProjectManagerWeb.Auth;

public static class GitHubAllowList
{
    /// <summary>
    /// True when the principal's GitHub user ID (the NameIdentifier claim set by the
    /// GitHub sign-in handler) is in the allow-list.
    /// </summary>
    public static bool IsAllowed(ClaimsPrincipal? user, GitHubAuthOptions options)
    {
        var id = user?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return long.TryParse(id, out var userId) && options.AllowedUserIds.Contains(userId);
    }
}

/// <summary>
/// Requires the signed-in user to be on the allow-list. Checked on every request,
/// so removing an ID from the allow-list locks out an existing session too.
/// </summary>
public class AllowedGitHubUserRequirement : IAuthorizationRequirement;

public class AllowedGitHubUserHandler(IOptionsMonitor<GitHubAuthOptions> options)
    : AuthorizationHandler<AllowedGitHubUserRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, AllowedGitHubUserRequirement requirement)
    {
        if (GitHubAllowList.IsAllowed(context.User, options.CurrentValue))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
