using System.Text.RegularExpressions;

namespace ProjectManagerWeb.Domain;

public enum SupportStatus
{
    Supported,
    NotApplicable,
    Unknown,
    EndingSoon,
    OutOfSupport,
}

/// <summary>One .NET release channel from Microsoft's release metadata, e.g. "10.0".</summary>
public sealed record DotNetChannel(string Version, string ReleaseType, string SupportPhase, DateOnly? EndOfSupport);

public sealed record FrameworkAssessment(string TargetFramework, SupportStatus Status, string Description);

/// <summary>
/// Decides whether a target framework moniker (net8.0, net10.0-windows, netcoreapp3.1,
/// net48, netstandard2.0, ...) is still supported, using Microsoft's own end-of-support
/// dates rather than dates written into this app.
/// </summary>
public static partial class FrameworkSupport
{
    /// <summary>Support ending within this many days counts as "ending soon".</summary>
    public const int EndingSoonDays = 180;

    [GeneratedRegex(@"^net(?<major>\d+)\.(?<minor>\d+)$")]
    private static partial Regex ModernNet();

    [GeneratedRegex(@"^netcoreapp(?<major>\d+)\.(?<minor>\d+)$")]
    private static partial Regex NetCoreApp();

    [GeneratedRegex(@"^net(?<version>\d{2,3})$")]
    private static partial Regex NetFramework();

    // .NET Framework 4.6.2 and later are supported for as long as the Windows versions they ship with.
    private static readonly HashSet<string> SupportedNetFramework = ["462", "47", "471", "472", "48", "481"];

    /// <summary>The release channel ("8.0") for a modern .NET or .NET Core target; null otherwise.</summary>
    public static string? ChannelFor(string targetFramework)
    {
        var tfm = StripPlatform(targetFramework);
        var match = ModernNet().Match(tfm);
        if (!match.Success)
        {
            match = NetCoreApp().Match(tfm);
        }

        return match.Success ? $"{match.Groups["major"].Value}.{match.Groups["minor"].Value}" : null;
    }

    public static FrameworkAssessment Assess(string targetFramework, IReadOnlyDictionary<string, DotNetChannel> channels, DateOnly today)
    {
        if (targetFramework.StartsWith("$("))
        {
            return new(targetFramework, SupportStatus.Unknown, "Set from an MSBuild property this scan can't resolve");
        }

        var tfm = StripPlatform(targetFramework);

        if (tfm.StartsWith("netstandard"))
        {
            return new(targetFramework, SupportStatus.NotApplicable, "Library target; support depends on the app that uses it");
        }

        if (NetFramework().Match(tfm) is { Success: true } framework)
        {
            return SupportedNetFramework.Contains(framework.Groups["version"].Value)
                ? new(targetFramework, SupportStatus.Supported, ".NET Framework, supported with Windows")
                : new(targetFramework, SupportStatus.OutOfSupport, ".NET Framework version before 4.6.2, out of support");
        }

        if (ChannelFor(targetFramework) is not { } channelVersion)
        {
            return new(targetFramework, SupportStatus.Unknown, "Not a recognized .NET target");
        }

        if (!channels.TryGetValue(channelVersion, out var channel))
        {
            return channels.Count == 0
                ? new(targetFramework, SupportStatus.Unknown, ".NET support dates aren't available right now")
                : new(targetFramework, SupportStatus.Unknown, $".NET {channelVersion} isn't in Microsoft's release list");
        }

        var kind = channel.ReleaseType.ToUpperInvariant();
        if (channel.EndOfSupport is not { } end)
        {
            return new(targetFramework, SupportStatus.Supported, $".NET {channelVersion} ({kind}, {channel.SupportPhase})");
        }

        if (end < today || channel.SupportPhase == "eol")
        {
            return new(targetFramework, SupportStatus.OutOfSupport, $".NET {channelVersion} ({kind}) out of support since {end:MMM d, yyyy}");
        }

        return end <= today.AddDays(EndingSoonDays)
            ? new(targetFramework, SupportStatus.EndingSoon, $".NET {channelVersion} ({kind}) support ends {end:MMM d, yyyy}")
            : new(targetFramework, SupportStatus.Supported, $".NET {channelVersion} ({kind}) supported until {end:MMM d, yyyy}");
    }

    /// <summary>True if the target is a modern .NET framework a project can upgrade to (e.g. net11.0).</summary>
    public static bool IsUpgradeTarget(string? target) =>
        target is not null && ModernNet().IsMatch(target.Trim().ToLowerInvariant());

    /// <summary>
    /// Whether a project's targets have reached an upgrade target: every .NET target is at
    /// least that version. netstandard targets (libraries for any runtime) and unresolved
    /// $(...) values are ignored; a .NET Framework target means "not there yet". A project
    /// with nothing to judge hasn't reached it.
    /// </summary>
    public static bool MeetsTarget(IEnumerable<string> targetFrameworks, string target)
    {
        if (ChannelFor(target) is not { } targetChannel)
        {
            return false;
        }

        var wanted = Version.Parse(targetChannel);
        var considered = targetFrameworks
            .Select(t => t.Trim())
            .Where(t => !t.StartsWith("$(") && !t.StartsWith("netstandard", StringComparison.OrdinalIgnoreCase))
            .ToList();

        return considered.Count > 0
            && considered.All(t => ChannelFor(t) is { } channel && Version.Parse(channel) >= wanted);
    }

    /// <summary>The most urgent status among a project's targets.</summary>
    public static SupportStatus Worst(IEnumerable<FrameworkAssessment> assessments) =>
        assessments.Select(a => a.Status).DefaultIfEmpty(SupportStatus.NotApplicable).Max();

    public static string BadgeClass(SupportStatus status) => status switch
    {
        SupportStatus.Supported => "text-bg-success",
        SupportStatus.EndingSoon => "text-bg-warning",
        SupportStatus.OutOfSupport => "text-bg-danger",
        _ => "text-bg-light border",
    };

    /// <summary>"net8.0-windows10.0.19041" → "net8.0".</summary>
    private static string StripPlatform(string targetFramework)
    {
        var tfm = targetFramework.Trim().ToLowerInvariant();
        var dash = tfm.IndexOf('-');
        return dash > 0 ? tfm[..dash] : tfm;
    }
}
