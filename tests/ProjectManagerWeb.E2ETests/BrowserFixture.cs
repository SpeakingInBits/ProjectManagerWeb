using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using ProjectManagerWeb.Tests.Integration;

namespace ProjectManagerWeb.E2ETests;

/// <summary>
/// The app factory from the integration tests, started on real Kestrel (a browser can't
/// reach TestServer) on a free localhost port.
/// </summary>
public class KestrelAppFactory : AppFactory
{
    public KestrelAppFactory() => UseKestrel(0);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        // The app runs as "Testing", where ASP.NET Core doesn't serve build-time static web
        // assets (blazor.web.js, scoped CSS, .razor.js) as it does in Development. The
        // HTTP-only tests never fetch them; a browser does.
        builder.UseStaticWebAssets();
        builder.ConfigureServices(services => services.AddSingleton<IStartupFilter>(new OutageFilter(this)));
    }

    /// <summary>
    /// While true, the server drops every connection without answering, so the browser's
    /// requests (the service worker's included) fail as they would with no network.
    /// Playwright's offline emulation doesn't reliably reach service workers (it does on
    /// Windows, not on the Linux CI runner), so tests of offline behavior use this instead.
    /// </summary>
    public bool SimulateOutage { get; set; }

    private sealed class OutageFilter(KestrelAppFactory factory) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, nextMiddleware) =>
            {
                if (factory.SimulateOutage)
                {
                    context.Abort();
                    return;
                }
                await nextMiddleware(context);
            });
            next(app);
        };
    }

    /// <summary>The address the app listens on, such as http://127.0.0.1:51234.</summary>
    public string ServerAddress
    {
        get
        {
            StartServer();
            var addresses = Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!;
            return addresses.Addresses.First();
        }
    }
}

/// <summary>
/// One running app and one headless Chromium, shared by every E2E test. Each test gets
/// its own browser context (cookies, storage) signed in as a given GitHub user.
/// </summary>
public sealed class BrowserFixture : IAsyncLifetime
{
    public KestrelAppFactory App { get; } = new();

    public string BaseUrl { get; private set; } = "";

    private IPlaywright? _playwright;
    private IBrowser? _browser;

    public async Task InitializeAsync()
    {
        BaseUrl = App.ServerAddress.TrimEnd('/') + "/";
        _playwright = await Playwright.CreateAsync();
        try
        {
            _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
            {
                // PWDEBUG-style local debugging: set HEADED=1 to watch the tests run.
                Headless = Environment.GetEnvironmentVariable("HEADED") != "1",
            });
        }
        catch (PlaywrightException ex) when (ex.Message.Contains("Executable doesn't exist", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Playwright's Chromium isn't installed. Build the solution, then run once: " +
                "pwsh tests/ProjectManagerWeb.E2ETests/bin/Debug/net11.0/playwright.ps1 install chromium",
                ex);
        }
    }

    /// <summary>
    /// A new page whose every request (page loads, fetches and the Blazor websocket
    /// handshake) carries the test sign-in header for <paramref name="gitHubUserId"/>.
    /// </summary>
    public async Task<IPage> NewPageAsync(long gitHubUserId = AppFactory.AllowedUserId, string? login = null)
    {
        var headers = new Dictionary<string, string> { [TestAuthHandler.HeaderName] = gitHubUserId.ToString() };
        if (login is not null)
        {
            headers[TestAuthHandler.LoginHeaderName] = login;
        }

        var context = await _browser!.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = BaseUrl,
            ExtraHTTPHeaders = headers,
        });
        context.SetDefaultTimeout(15_000);
        return await context.NewPageAsync();
    }

    public async Task DisposeAsync()
    {
        if (_browser is not null)
        {
            await _browser.DisposeAsync();
        }
        _playwright?.Dispose();
        await ((IAsyncLifetime)App).DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public class BrowserCollection : ICollectionFixture<BrowserFixture>
{
    public const string Name = "Browser";
}
