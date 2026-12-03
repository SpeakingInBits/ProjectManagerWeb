using AspNet.Security.OAuth.GitHub;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace ProjectManagerWeb.Auth;

public static class AuthSetup
{
    /// <summary>
    /// Sign-in is GitHub only, and only for the user IDs in GitHub:AllowedUserIds.
    /// Every page requires that by default; pages that must work signed out opt out
    /// with [AllowAnonymous].
    /// </summary>
    public static IServiceCollection AddGitHubOwnerAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<GitHubAuthOptions>()
            .Bind(configuration.GetSection(GitHubAuthOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<GitHubAuthOptions>, GitHubAuthOptionsValidator>();

        services.AddAuthentication(options =>
            {
                options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                // Signed-out visitors go straight to GitHub; there is no local login form.
                options.DefaultChallengeScheme = GitHubAuthenticationDefaults.AuthenticationScheme;
            })
            .AddCookie(options =>
            {
                options.Cookie.Name = "ProjectManagerWeb.Auth";
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.ExpireTimeSpan = TimeSpan.FromDays(14);
                options.SlidingExpiration = true;
                options.AccessDeniedPath = "/access-denied";
            })
            .AddGitHub();

        // Configure the GitHub handler from our validated options rather than raw config.
        services.AddOptions<GitHubAuthenticationOptions>(GitHubAuthenticationDefaults.AuthenticationScheme)
            .Configure<IOptions<GitHubAuthOptions>>((github, settings) =>
            {
                github.ClientId = settings.Value.ClientId;
                github.ClientSecret = settings.Value.ClientSecret;
                // Phase 1 only needs to know who signed in, so the user token is not kept.
                github.SaveTokens = false;

                github.Events.OnTicketReceived = context =>
                {
                    var current = context.HttpContext.RequestServices
                        .GetRequiredService<IOptionsMonitor<GitHubAuthOptions>>().CurrentValue;

                    if (!GitHubAllowList.IsAllowed(context.Principal, current))
                    {
                        var logger = context.HttpContext.RequestServices
                            .GetRequiredService<ILoggerFactory>().CreateLogger(typeof(AuthSetup));
                        logger.LogWarning(
                            "Rejected GitHub sign-in for user {GitHubLogin} ({GitHubUserId}): not in GitHub:AllowedUserIds.",
                            context.Principal?.Identity?.Name,
                            context.Principal?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value);

                        // HandleResponse stops the handler before it signs the user in,
                        // so a rejected user never gets an auth cookie.
                        context.Response.Redirect($"{context.Request.PathBase}/access-denied");
                        context.HandleResponse();
                    }

                    return Task.CompletedTask;
                };

                github.Events.OnRemoteFailure = context =>
                {
                    // For example, the user clicked Cancel on GitHub's authorize page.
                    context.Response.Redirect($"{context.Request.PathBase}/signed-out?failed=true");
                    context.HandleResponse();
                    return Task.CompletedTask;
                };
            });

        services.AddSingleton<IAuthorizationHandler, AllowedGitHubUserHandler>();

        var ownerOnly = new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .AddRequirements(new AllowedGitHubUserRequirement())
            .Build();

        services.AddAuthorizationBuilder()
            .SetDefaultPolicy(ownerOnly)
            .SetFallbackPolicy(ownerOnly);

        services.AddCascadingAuthenticationState();

        return services;
    }

    public static IEndpointRouteBuilder MapAccountEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var account = endpoints.MapGroup("/account").AllowAnonymous();

        account.MapGet("/login", (string? returnUrl) =>
        {
            var redirect = IsLocalUrl(returnUrl) ? returnUrl! : "/";
            return TypedResults.Challenge(
                new AuthenticationProperties { RedirectUri = redirect },
                [GitHubAuthenticationDefaults.AuthenticationScheme]);
        });

        account.MapPost("/logout", async (HttpContext context, IAntiforgery antiforgery) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context))
            {
                return Results.BadRequest();
            }

            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.LocalRedirect("~/signed-out");
        });

        return endpoints;
    }

    /// <summary>Only allow redirects to paths on this site, never to another host.</summary>
    public static bool IsLocalUrl(string? url) =>
        !string.IsNullOrEmpty(url)
        && url[0] == '/'
        && (url.Length == 1 || (url[1] != '/' && url[1] != '\\'));
}
