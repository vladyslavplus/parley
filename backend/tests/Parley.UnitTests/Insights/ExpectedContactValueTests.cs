using AwesomeAssertions;
using Parley.Insights.Domain.Priority;
using Xunit;

namespace Parley.UnitTests.Insights;

/// <summary>The value hierarchy of a contact and the expected value with the contact cost subtracted.</summary>
public sealed class ExpectedContactValueTests
{
    [Fact]
    public void ResolveContactValue_PrefersPositiveClv_ThenDefaultConversionValue_ThenAverageOrderValue_ThenZero()
    {
        ExpectedContactValue.ResolveContactValue(500m, 80m, 40m).Should().Be(500m);
        ExpectedContactValue.ResolveContactValue(0m, 80m, 40m).Should().Be(80m);
        ExpectedContactValue.ResolveContactValue(-10m, 0m, 40m).Should().Be(40m);
        ExpectedContactValue.ResolveContactValue(null, null, 40m).Should().Be(40m);
        ExpectedContactValue.ResolveContactValue(null, null, 0m).Should().Be(0m);
        ExpectedContactValue.ResolveContactValue(null, null, null).Should().Be(0m);
    }

    [Fact]
    public void Compute_MultipliesUpliftByContactValue_AndSubtractsContactCost()
    {
        var value = ExpectedContactValue.Compute(uplift: 0.2m, clvValue: 500m, defaultConversionValue: 80m, averageOrderValue: 40m, contactCost: 5m);

        value.Should().Be(95m, "0.2 * 500 - 5");
    }

    [Fact]
    public void Compute_CanBeNegative_WhenContactCostExceedsTheExpectedGain()
    {
        var value = ExpectedContactValue.Compute(uplift: 0.1m, clvValue: 100m, defaultConversionValue: null, averageOrderValue: null, contactCost: 20m);

        value.Should().Be(-10m);
    }

    [Fact]
    public void Compute_RoundsToTwoDecimals_AwayFromZero()
    {
        var value = ExpectedContactValue.Compute(uplift: 0.5m, clvValue: 2.01m, defaultConversionValue: null, averageOrderValue: null, contactCost: 0m);

        value.Should().Be(1.01m, "1.005 rounds up at the half");
    }

    [Fact]
    public void Compute_FallsBackThroughTheHierarchy_WhenClvIsMissing()
    {
        ExpectedContactValue.Compute(0.5m, null, 80m, 40m, 1m).Should().Be(39m);
        ExpectedContactValue.Compute(0.5m, null, null, 40m, 1m).Should().Be(19m);
        ExpectedContactValue.Compute(0.5m, null, null, null, 1m).Should().Be(-1m);
    }
}
