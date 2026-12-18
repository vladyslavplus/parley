using AwesomeAssertions;
using Parley.Campaigns.Domain.Suppressions;
using Xunit;

namespace Parley.UnitTests.Campaigns.Suppressions;

public sealed class SuppressionReasonsTests
{
    [Fact]
    public void All_ContainsEveryReasonInDisplayOrder()
    {
        SuppressionReasons.All.Should().Equal(
            SuppressionReasons.Unsubscribed,
            SuppressionReasons.Manual,
            SuppressionReasons.HardBounce,
            SuppressionReasons.Complaint);
    }

    [Theory]
    [InlineData("unsubscribed", true)]
    [InlineData("manual", true)]
    [InlineData("hard_bounce", true)]
    [InlineData("complaint", true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("unknown", false)]
    [InlineData("Manual", false)]
    public void IsKnown_RecognizesOnlyTheDefinedReasons(string? value, bool expected)
    {
        SuppressionReasons.IsKnown(value).Should().Be(expected);
    }
}
