using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ProjectManagerWeb.Auth;
using ProjectManagerWeb.Components;
using ProjectManagerWeb.Data;
using ProjectManagerWeb.GitHub;
using ProjectManagerWeb.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// Database: SQL Server LocalDB locally, Azure SQL in Azure.
var connectionString = builder.Configuration.GetConnectionString("Default");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException("ConnectionStrings:Default is missing. See docs/setup.md.");
}

builder.Services.AddDbContextFactory<AppDbContext>(options =>
    options.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure()));
builder.Services.AddDatabaseDeveloperPageExceptionFilter();

builder.Services.AddGitHubOwnerAuthentication(builder.Configuration);

builder.Services.Configure<AppOptions>(builder.Configuration.GetSection(AppOptions.SectionName));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<AppClock>();
builder.Services.AddScoped<ProjectTaskService>();
builder.Services.AddSingleton<CampaignService>();

// GitHub sync (optional): reads repo data as the GitHub App. See docs/setup.md.
builder.Services.AddOptions<GitHubAppOptions>()
    .Bind(builder.Configuration.GetSection(GitHubAppOptions.SectionName))
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<GitHubAppOptions>, GitHubAppOptionsValidator>();
builder.Services.AddHttpClient(GitHubAppClient.HttpClientName, client =>
{
    client.BaseAddress = new Uri("https://api.github.com/");
    client.DefaultRequestHeaders.UserAgent.ParseAdd("ProjectManagerWeb");
    client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
    client.Timeout = TimeSpan.FromSeconds(30);
});
builder.Services.AddSingleton<GitHubAppClient>();
builder.Services.AddSingleton<RepoHealthReader>();
builder.Services.AddSingleton<RepoScanner>();
builder.Services.AddHttpClient(DotNetReleaseService.HttpClientName, client =>
{
    client.DefaultRequestHeaders.UserAgent.ParseAdd("ProjectManagerWeb");
    client.Timeout = TimeSpan.FromSeconds(15);
});
builder.Services.AddSingleton<DotNetReleaseService>();
builder.Services.AddSingleton<GitHubSyncService>();

// GitHub webhooks (optional): refresh a repo as soon as it changes. See docs/setup.md.
builder.Services.AddSingleton<WebhookRefreshQueue>();
builder.Services.AddHostedService<WebhookRefreshWorker>();

var app = builder.Build();

if (app.Configuration.GetValue("Database:MigrateOnStartup", true))
{
    await using var scope = app.Services.CreateAsyncScope();
    var dbFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>();
    await using var db = await dbFactory.CreateDbContextAsync();
    await db.Database.MigrateAsync();
}

if (app.Environment.IsDevelopment())
{
    app.UseMigrationsEndPoint();
}
else
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

// CSS, JS and images must load on the signed-out pages too, and the installable-app files
// (manifest.webmanifest, icons/, service-worker.js, offline.html) are fetched without the
// sign-in cookie. This covers every file in wwwroot.
app.MapStaticAssets().AllowAnonymous();
app.MapAccountEndpoints();
app.MapGitHubWebhook();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();

// Lets the integration tests start the app with WebApplicationFactory<Program>.
public partial class Program;
