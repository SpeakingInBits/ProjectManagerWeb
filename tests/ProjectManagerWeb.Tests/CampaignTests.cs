using System.ComponentModel.DataAnnotations;
using ProjectManagerWeb.Components.Pages.Campaigns;
using ProjectManagerWeb.Data;
using ProjectManagerWeb.Domain;

namespace ProjectManagerWeb.Tests;

public class MeetsTargetTests
{
    [Theory]
    [InlineData("net11.0", true)]
    [InlineData("net11.0,net11.0-windows", true)]
    [InlineData("net12.0", true)]
    [InlineData("net11.0,netstandard2.0", true)] // libraries for any runtime don't hold it back
    [InlineData("net8.0,net11.0", false)] // still multi-targets an old version
    [InlineData("net10.0", false)]
    [InlineData("net48", false)] // .NET Framework isn't there yet
    [InlineData("netstandard2.0", false)] // nothing to judge
    [InlineData("", false)] // not scanned / no .NET projects
    public void Every_dotnet_target_must_reach_the_version(string frameworks, bool expected)
    {
        var tfms = frameworks.Split(',', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(expected, FrameworkSupport.MeetsTarget(tfms, "net11.0"));
    }

    [Theory]
    [InlineData("net11.0", true)]
    [InlineData(" NET10.0 ", true)]
    [InlineData("net11.0-windows", false)]
    [InlineData("netstandard2.1", false)]
    [InlineData("11", false)]
    [InlineData(null, false)]
    public void Upgrade_target_must_be_a_plain_dotnet_version(string? target, bool expected)
    {
        Assert.Equal(expected, FrameworkSupport.IsUpgradeTarget(target));
    }
}

public class CampaignFormTests
{
    private static List<ValidationResult> Validate(CampaignForm form)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(form, new ValidationContext(form), results, validateAllProperties: true);
        return results;
    }

    [Fact]
    public void Upgrade_campaign_needs_a_valid_target()
    {
        var form = new CampaignForm { Name = "Upgrade", TaskTitle = "Upgrade", TargetFramework = "eleven" };

        Assert.Contains(Validate(form), r => r.MemberNames.Contains(nameof(CampaignForm.TargetFramework)));
    }

    [Fact]
    public void General_campaign_ignores_the_target()
    {
        var form = new CampaignForm { Name = "Key Vault", TaskTitle = "Move secrets", Kind = CampaignKind.General, TargetFramework = "whatever" };

        Assert.Empty(Validate(form));
        Assert.Null(form.ToCampaign().TargetFramework);
    }

    [Fact]
    public void Target_is_normalized()
    {
        var form = new CampaignForm { Name = "Upgrade", TaskTitle = "Upgrade", TargetFramework = " NET11.0 " };

        Assert.Equal("net11.0", form.ToCampaign().TargetFramework);
    }
}
