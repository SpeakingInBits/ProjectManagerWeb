using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ProjectManagerWeb.Data;
using ProjectManagerWeb.GitHub;

namespace ProjectManagerWeb.Tests.Integration;

/// <summary>
/// Runs the real app against a throwaway database (LocalDB, or the SQL Server named
/// by the TEST_SQL_CONNECTION environment variable). Requests sign in through
/// a test scheme instead of GitHub: send the X-Test-GitHub-Id header to act as
/// that GitHub user ID; send nothing to be signed out. Everything else, including
/// the GitHub challenge and the allow-list policy, is the app's own code.
/// </summary>
public class AppFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const long AllowedUserId = 1001;
    public const long OtherUserId = 2002;

    /// <summary>
    /// Environment variable with a SQL Server connection string (without a database name)
    /// to test against instead of LocalDB. CI sets it to a SQL Server container.
    /// </summary>
    public const string SqlServerVariable = "TEST_SQL_CONNECTION";

    private const string LocalDb = "Server=(localdb)\\MSSQLLocalDB;Trusted_Connection=True";

    private readonly string _connectionString = new SqlConnectionStringBuilder(
        Environment.GetEnvironmentVariable(SqlServerVariable) is { Length: > 0 } server ? server : LocalDb)
    {
        InitialCatalog = $"ProjectManagerWeb_Tests_{Guid.NewGuid():N}",
        MultipleActiveResultSets = true,
    }.ConnectionString;

    /// <summary>The webhook secret the app is configured with; sign test deliveries with it.</summary>
    public const string WebhookSecret = "test-webhook-secret";

    /// <summary>The fake api.github.com every GitHub call goes to.</summary>
    public FakeGitHub GitHub { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", _connectionString);
        builder.UseSetting("GitHub:ClientId", "test-client-id");
        builder.UseSetting("GitHub:ClientSecret", "test-client-secret");
        builder.UseSetting("GitHub:AllowedUserIds:0", AllowedUserId.ToString());
        using (var key = RSA.Create(2048))
        {
            builder.UseSetting("GitHub:PrivateKey", key.ExportRSAPrivateKeyPem());
        }
        builder.UseSetting("GitHub:WebhookSecret", WebhookSecret);
        builder.UseSetting("GitHub:WebhookDelaySeconds", "0");

        builder.ConfigureTestServices(services =>
        {
            services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, null);
            // Authenticate with the test scheme; challenges still go to GitHub and
            // forbids still go to the cookie handler's access-denied page.
            services.Configure<AuthenticationOptions>(o => o.DefaultAuthenticateScheme = TestAuthHandler.SchemeName);

            services.AddHttpClient(GitHubAppClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => GitHub);
            services.AddHttpClient(ProjectManagerWeb.Services.DotNetReleaseService.HttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => new FakeDotNetReleases());
        });
    }

    public HttpClient CreateClientAs(long? gitHubUserId)
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        if (gitHubUserId is { } id)
        {
            client.DefaultRequestHeaders.Add(TestAuthHandler.HeaderName, id.ToString());
        }
        return client;
    }

    public async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        var factory = Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using var db = await factory.CreateDbContextAsync();
        return await action(db);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    async Task IAsyncLifetime.DisposeAsync()
    {
        await WithDbAsync(db => db.Database.EnsureDeletedAsync());
        await base.DisposeAsync();
    }
}

public class TestAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Test";
    public const string HeaderName = "X-Test-GitHub-Id";

    /// <summary>Optional: the GitHub login to sign in as (default "test-user-{id}").</summary>
    public const string LoginHeaderName = "X-Test-GitHub-Login";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(HeaderName, out var id))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var login = Request.Headers.TryGetValue(LoginHeaderName, out var name) ? name.ToString() : $"test-user-{id}";
        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, id.ToString()), new Claim(ClaimTypes.Name, login)],
            SchemeName);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }
}
