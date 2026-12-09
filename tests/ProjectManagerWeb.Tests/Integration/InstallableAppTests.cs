using System.Net;
using System.Text.Json;

namespace ProjectManagerWeb.Tests.Integration;

/// <summary>
/// The files that make the app installable (a Progressive Web App). Browsers fetch the
/// manifest and icons without the sign-in cookie, and the service worker must register
/// on the signed-out pages too, so all of them are served anonymously.
/// </summary>
[Trait("Category", "Integration")]
public class InstallableAppTests(AppFactory factory) : IClassFixture<AppFactory>
{
    [Theory]
    [InlineData("/manifest.webmanifest", "application/manifest+json")]
    [InlineData("/service-worker.js", "text/javascript")]
    [InlineData("/offline.html", "text/html")]
    [InlineData("/js/pwa.js", "text/javascript")]
    [InlineData("/icons/icon-192.png", "image/png")]
    [InlineData("/icons/icon-512.png", "image/png")]
    [InlineData("/icons/icon-maskable-192.png", "image/png")]
    [InlineData("/icons/icon-maskable-512.png", "image/png")]
    [InlineData("/icons/apple-touch-icon.png", "image/png")]
    public async Task App_files_are_served_without_signing_in(string path, string contentType)
    {
        var response = await factory.CreateClientAs(null).GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(contentType, response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Service_worker_is_never_cached_long()
    {
        // A cached service worker would keep an old version running after a deploy.
        var response = await factory.CreateClientAs(null).GetAsync("/service-worker.js");

        Assert.True(response.Headers.CacheControl?.NoCache, $"Cache-Control was '{response.Headers.CacheControl}'.");
    }

    [Fact]
    public async Task Manifest_meets_install_requirements()
    {
        var client = factory.CreateClientAs(null);
        using var manifest = JsonDocument.Parse(await client.GetStringAsync("/manifest.webmanifest"));
        var root = manifest.RootElement;

        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("name").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("short_name").GetString()));
        Assert.Equal("/", root.GetProperty("start_url").GetString());
        Assert.Equal("standalone", root.GetProperty("display").GetString());
        Assert.Equal("#052767", root.GetProperty("theme_color").GetString());

        var icons = root.GetProperty("icons").EnumerateArray()
            .Select(i => (Src: i.GetProperty("src").GetString()!, Sizes: i.GetProperty("sizes").GetString(), Purpose: i.GetProperty("purpose").GetString()))
            .ToList();
        foreach (var size in new[] { "192x192", "512x512" })
        {
            Assert.Contains(icons, i => i.Sizes == size && i.Purpose == "any");
            Assert.Contains(icons, i => i.Sizes == size && i.Purpose == "maskable");
        }
        foreach (var icon in icons)
        {
            var response = await client.GetAsync("/" + icon.Src);
            Assert.True(response.IsSuccessStatusCode, $"{icon.Src}: {response.StatusCode}");
        }
    }

    [Theory]
    [InlineData("/signed-out", null)]
    [InlineData("/", AppFactory.AllowedUserId)]
    public async Task Pages_link_the_manifest_and_register_the_service_worker(string path, long? userId)
    {
        var html = await factory.CreateClientAs(userId).GetStringAsync(path);

        Assert.Contains("<link rel=\"manifest\" href=\"manifest.webmanifest\"", html);
        Assert.Contains("<link rel=\"apple-touch-icon\" href=\"icons/apple-touch-icon.png\"", html);
        Assert.Contains("<meta name=\"theme-color\" content=\"#052767\"", html);
        Assert.Contains("<meta name=\"apple-mobile-web-app-capable\" content=\"yes\"", html);
        Assert.Contains("viewport-fit=cover", html);
        Assert.Matches(@"<script src=""js/pwa(\.[a-z0-9]+)?\.js""", html);
    }
}
