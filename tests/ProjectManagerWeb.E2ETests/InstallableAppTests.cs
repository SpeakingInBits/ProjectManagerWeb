using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace ProjectManagerWeb.E2ETests;

/// <summary>
/// The service worker that makes the app installable: it registers, leaves the app
/// working, and shows the offline page when there's no network.
/// </summary>
[Trait("Category", "E2E")]
[Collection(BrowserCollection.Name)]
public class InstallableAppTests(BrowserFixture fixture)
{
    [Fact]
    public async Task Service_worker_registers_and_app_still_connects()
    {
        var page = await fixture.NewPageAsync();
        await page.GotoAsync("");

        var scriptUrl = await page.EvaluateAsync<string>(
            "navigator.serviceWorker.ready.then(r => r.active.scriptURL)");
        Assert.Equal(fixture.BaseUrl + "service-worker.js", scriptUrl);

        // Pages loaded through the service worker still sign in and open the circuit.
        var circuit = page.WaitForWebSocketAsync(new() { Predicate = ws => ws.Url.Contains("/_blazor") });
        await page.GotoAsync("projects");
        Assert.True(await page.EvaluateAsync<bool>("navigator.serviceWorker.controller !== null"));
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Projects", Level = 1 })).ToBeVisibleAsync();
        Assert.False((await circuit).IsClosed);
        await Expect(page.Locator("#blazor-error-ui")).Not.ToBeVisibleAsync();
    }

    [Fact]
    public async Task Chrome_finds_nothing_blocking_install()
    {
        var page = await fixture.NewPageAsync();
        await page.GotoAsync("");
        await page.EvaluateAsync("navigator.serviceWorker.ready");

        // Chrome's own installability check (manifest, icons, service worker, secure origin).
        var cdp = await page.Context.NewCDPSessionAsync(page);
        var result = await cdp.SendAsync("Page.getInstallabilityErrors");
        var errors = result!.Value.GetProperty("installabilityErrors").EnumerateArray()
            .Select(e => e.GetProperty("errorId").GetString()).ToList();
        Assert.Empty(errors);

        // Chrome found the manifest link and parsed it cleanly. (Chrome no longer requires
        // display: standalone to install, so the integration tests check that instead.)
        var manifest = (await cdp.SendAsync("Page.getAppManifest"))!.Value;
        Assert.Equal(fixture.BaseUrl + "manifest.webmanifest", manifest.GetProperty("url").GetString());
        Assert.Empty(manifest.GetProperty("errors").EnumerateArray());
    }

    [Fact]
    public async Task Offline_navigation_shows_the_offline_page()
    {
        var page = await fixture.NewPageAsync();
        await page.GotoAsync("");
        await page.EvaluateAsync("navigator.serviceWorker.ready");

        // The server stops answering. Navigations go through the service worker, whose
        // fetch now fails, so it serves the cached offline page instead.
        fixture.App.SimulateOutage = true;
        try
        {
            await page.GotoAsync("tasks");
            await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "You're offline" })).ToBeVisibleAsync();
        }
        finally
        {
            fixture.App.SimulateOutage = false;
        }
    }
}
