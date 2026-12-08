using System.Text.Json;
using System.Xml.Linq;
using ProjectManagerWeb.Data;
using ProjectManagerWeb.Domain;
using ProjectManagerWeb.GitHub;
using ProjectManagerWeb.Services;
using ProjectManagerWeb.Tests.Integration;

namespace ProjectManagerWeb.Tests;

public class FrameworkSupportTests
{
    private static readonly IReadOnlyDictionary<string, DotNetChannel> Channels =
        DotNetReleaseService.Parse(JsonDocument.Parse(FakeDotNetReleases.ReleasesIndex));

    private static readonly DateOnly Today = new(2026, 12, 7);

    [Theory]
    [InlineData("net8.0", SupportStatus.OutOfSupport, ".NET 8.0 (LTS) out of support since Nov 10, 2026")]
    [InlineData("net9.0-windows", SupportStatus.OutOfSupport, ".NET 9.0 (STS) out of support since Nov 10, 2026")]
    [InlineData("net10.0", SupportStatus.Supported, ".NET 10.0 (LTS) supported until Nov 14, 2028")]
    [InlineData("net11.0-android", SupportStatus.Supported, ".NET 11.0 (STS) supported until Nov 14, 2028")]
    [InlineData("netcoreapp3.1", SupportStatus.OutOfSupport, ".NET 3.1 (LTS) out of support since Dec 13, 2022")]
    [InlineData("netstandard2.0", SupportStatus.NotApplicable, "Library target; support depends on the app that uses it")]
    [InlineData("net48", SupportStatus.Supported, ".NET Framework, supported with Windows")]
    [InlineData("net452", SupportStatus.OutOfSupport, ".NET Framework version before 4.6.2, out of support")]
    [InlineData("$(DefaultTargetFramework)", SupportStatus.Unknown, "Set from an MSBuild property this scan can't resolve")]
    [InlineData("net12.0", SupportStatus.Unknown, ".NET 12.0 isn't in Microsoft's release list")]
    public void Assesses_targets_against_release_dates(string tfm, SupportStatus status, string description)
    {
        var assessment = FrameworkSupport.Assess(tfm, Channels, Today);

        Assert.Equal(status, assessment.Status);
        Assert.Equal(description, assessment.Description);
    }

    [Fact]
    public void Support_ending_within_six_months_is_ending_soon()
    {
        Assert.Equal(SupportStatus.EndingSoon, FrameworkSupport.Assess("net10.0", Channels, new DateOnly(2028, 8, 1)).Status);
    }

    [Fact]
    public void Without_release_data_the_status_is_unknown_not_guessed()
    {
        var assessment = FrameworkSupport.Assess("net8.0", new Dictionary<string, DotNetChannel>(), Today);

        Assert.Equal(SupportStatus.Unknown, assessment.Status);
    }

    [Fact]
    public void Worst_status_wins()
    {
        var assessments = new[] { "net10.0", "net8.0", "netstandard2.0" }.Select(t => FrameworkSupport.Assess(t, Channels, Today));

        Assert.Equal(SupportStatus.OutOfSupport, FrameworkSupport.Worst(assessments));
    }
}

public class ProjectFileParsingTests
{
    [Fact]
    public void Reads_sdk_style_single_and_multiple_targets()
    {
        var project = XDocument.Parse("""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFrameworks>net8.0; net10.0-windows</TargetFrameworks>
              </PropertyGroup>
              <PropertyGroup Condition="'$(Configuration)' == 'Debug'">
                <TargetFramework>net11.0</TargetFramework>
              </PropertyGroup>
            </Project>
            """);

        Assert.Equal(["net8.0", "net10.0-windows", "net11.0"], RepoScanner.ReadTargetFrameworks(project));
    }

    [Fact]
    public void Reads_old_style_dotnet_framework_projects()
    {
        var project = XDocument.Parse("""
            <Project ToolsVersion="15.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
              <PropertyGroup>
                <TargetFrameworkVersion>v4.7.2</TargetFrameworkVersion>
              </PropertyGroup>
            </Project>
            """);

        Assert.Equal(["net472"], RepoScanner.ReadTargetFrameworks(project));
    }

    [Fact]
    public void Parses_project_files_saved_with_a_byte_order_mark()
    {
        Assert.True(RepoScanner.TryParseXml("﻿<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>", out var project));
        Assert.Equal(["net11.0"], RepoScanner.ReadTargetFrameworks(project));
    }

    [Theory]
    [InlineData("""{ "sdk": { "version": "11.0.100", "rollForward": "latestFeature" } }""", "11.0.100")]
    [InlineData("{ // pinned for CI\n  \"sdk\": { \"version\": \"10.0.403\", }, }", "10.0.403")]
    [InlineData("""{ "msbuild-sdks": {} }""", null)]
    [InlineData("not json", null)]
    public void Reads_the_sdk_version_from_global_json(string json, string? expected)
    {
        Assert.Equal(expected, RepoScanner.ReadSdkVersion(json));
    }
}

public class ProjectMaintenanceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    private static RepoSnapshot Scanned(bool userSecrets, bool keyVault) => new()
    {
        ScannedCommit = "abc",
        UsesUserSecrets = userSecrets,
        UsesKeyVault = keyVault,
    };

    [Theory]
    [InlineData(true, false, "User-secrets (local only)", true)]
    [InlineData(true, true, "Azure Key Vault (user-secrets for local development)", false)]
    [InlineData(false, true, "Azure Key Vault", false)]
    [InlineData(false, false, "None detected", false)]
    public void Secrets_are_detected_from_the_scan(bool userSecrets, bool keyVault, string label, bool localOnly)
    {
        var secrets = ProjectMaintenance.Secrets(new Project(), Scanned(userSecrets, keyVault))!;

        Assert.Equal(label, secrets.Label);
        Assert.Equal(localOnly, secrets.IsLocalOnly);
        Assert.True(secrets.IsDetected);
    }

    [Fact]
    public void Manual_choice_overrides_the_scan()
    {
        var project = new Project { SecretsStorageOverride = SecretsStorage.KeyVault };

        var secrets = ProjectMaintenance.Secrets(project, Scanned(userSecrets: true, keyVault: false))!;

        Assert.Equal("Azure Key Vault", secrets.Label);
        Assert.False(secrets.IsDetected);
        Assert.False(secrets.IsLocalOnly);
    }

    [Fact]
    public void Unscanned_project_without_override_has_no_secrets_info()
    {
        Assert.Null(ProjectMaintenance.Secrets(new Project(), new RepoSnapshot()));
    }

    [Fact]
    public void Stale_when_no_recent_push_or_archived_on_GitHub()
    {
        var active = new Project { Status = ProjectStatus.Active };

        Assert.Equal("No pushes in 200 days", ProjectMaintenance.StaleReason(active,
            new RepoSnapshot { SyncedAt = Now, PushedAt = Now.AddDays(-200) }, Now, 180));
        Assert.Equal("Archived on GitHub but active here", ProjectMaintenance.StaleReason(active,
            new RepoSnapshot { SyncedAt = Now, PushedAt = Now, IsArchived = true }, Now, 180));
        Assert.Null(ProjectMaintenance.StaleReason(active,
            new RepoSnapshot { SyncedAt = Now, PushedAt = Now.AddDays(-10) }, Now, 180));
        Assert.Null(ProjectMaintenance.StaleReason(new Project { Status = ProjectStatus.OnHold },
            new RepoSnapshot { SyncedAt = Now, PushedAt = Now.AddDays(-400) }, Now, 180));
    }
}
