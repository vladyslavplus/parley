using AwesomeAssertions;
using Parley.Campaigns.Domain.Campaigns;
using Xunit;

namespace Parley.UnitTests.Campaigns.Domain;

public sealed class CampaignStatusesTests
{
    [Fact]
    public void Paused_IsAKnownCampaignStatus()
    {
        CampaignStatuses.All.Should().Contain(CampaignStatuses.Paused);
        CampaignStatuses.IsKnown(CampaignStatuses.Paused).Should().BeTrue();
        CampaignStatuses.IsKnown("paused").Should().BeTrue();
        CampaignStatuses.IsKnown("unknown_status").Should().BeFalse();
    }
}
