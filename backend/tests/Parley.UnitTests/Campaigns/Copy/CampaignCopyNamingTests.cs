using AwesomeAssertions;
using Parley.Campaigns.Features.Campaigns.Copy;
using Parley.Campaigns.Shared;
using Xunit;

namespace Parley.UnitTests.Campaigns.Copy;

/// <summary>
/// Names of copied campaigns: the localized copy format applies to the source name, a caller-supplied name wins, and a
/// long source name is shortened so the whole formatted name fits the campaign name limit.
/// </summary>
public sealed class CampaignCopyNamingTests
{
    private const string EnglishFormat = "{0} (Copy)";

    private const string UkrainianFormat = "{0} (Копія)";

    [Fact]
    public void Resolve_WithNoRequestedName_UsesTheLocalizedCopyFormat()
    {
        CampaignCopyNaming.Resolve("Spring launch", null, EnglishFormat)
            .Should().Be("Spring launch (Copy)");
        CampaignCopyNaming.Resolve("Spring launch", "   ", UkrainianFormat)
            .Should().Be("Spring launch (Копія)");
    }

    [Fact]
    public void Resolve_WithRequestedName_TrimsAndUsesIt()
    {
        CampaignCopyNaming.Resolve("Spring launch", "  Autumn launch  ", EnglishFormat)
            .Should().Be("Autumn launch");
    }

    [Fact]
    public void Resolve_WhenSourceNameIsLong_ShortensTheBaseSoTheResultFits()
    {
        var source = new string('a', CampaignsLimits.NameMaximumLength + 50);

        var name = CampaignCopyNaming.Resolve(source, null, EnglishFormat);

        name.Length.Should().Be(CampaignsLimits.NameMaximumLength);
        name.Should().EndWith(" (Copy)");
        name.Should().StartWith(new string('a', CampaignsLimits.NameMaximumLength - " (Copy)".Length));
    }

    [Fact]
    public void Resolve_WhenTruncationWouldSplitASurrogatePair_DropsTheWholeCharacter()
    {
        var suffixLength = " (Copy)".Length;
        var source = new string('a', CampaignsLimits.NameMaximumLength - suffixLength - 1) + "😀";

        var name = CampaignCopyNaming.Resolve(source, null, EnglishFormat);

        name.Length.Should().BeLessThanOrEqualTo(CampaignsLimits.NameMaximumLength);
        name.Should().EndWith(" (Copy)");
        name.Should().NotContain("😀");
    }
}
