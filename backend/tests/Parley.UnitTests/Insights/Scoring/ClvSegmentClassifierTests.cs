using AwesomeAssertions;
using Parley.Insights.Contracts.Clv;
using Parley.Insights.Domain.Ml;
using Xunit;

namespace Parley.UnitTests.Insights.Scoring;

/// <summary>The four CLV quadrants, their inclusive boundaries and the quantile cutoff.</summary>
public sealed class ClvSegmentClassifierTests
{
    private const decimal Cutoff = 100m;
    private const decimal AliveThreshold = 0.50m;

    [Theory]
    [InlineData(100, 0.50, ClvSegmentNames.HighValueActive)]
    [InlineData(250, 0.90, ClvSegmentNames.HighValueActive)]
    [InlineData(100, 0.49, ClvSegmentNames.HighValueAtRisk)]
    [InlineData(99, 0.50, ClvSegmentNames.LowValueActive)]
    [InlineData(99, 0.49, ClvSegmentNames.LowValueAtRisk)]
    public void Classify_AllQuadrants_BoundariesInclusive(decimal clv, decimal pAlive, string expected) =>
        ClvSegmentClassifier.Classify(clv, pAlive, Cutoff, AliveThreshold).Should().Be(expected);

    [Fact]
    public void Classify_NonPositiveClv_IsNeverHighValue()
    {
        ClvSegmentClassifier.Classify(0m, 0.9m, valueCutoff: 0m, AliveThreshold).Should().Be(ClvSegmentNames.LowValueActive);
        ClvSegmentClassifier.Classify(-5m, 0.1m, valueCutoff: -10m, AliveThreshold).Should().Be(ClvSegmentNames.LowValueAtRisk);
    }

    [Fact]
    public void ComputeCutoff_EmptyList_ReturnsZero()
    {
        ClvSegmentClassifier.ComputeCutoff([], 0.5m).Should().Be(0m);
    }

    [Fact]
    public void ComputeCutoff_SingleValue_ReturnsThatValue()
    {
        ClvSegmentClassifier.ComputeCutoff([42m], 0.5m).Should().Be(42m);
    }

    [Fact]
    public void ComputeCutoff_UsesPositiveValues_AndInterpolatesTheQuantile()
    {
        ClvSegmentClassifier.ComputeCutoff([-100m, 0m, 100m, 200m], 0.5m).Should().Be(150m);
        ClvSegmentClassifier.ComputeCutoff([10m, 20m, 30m, 40m], 0.5m).Should().Be(25m);
    }

    [Fact]
    public void ComputeCutoff_WithNoPositiveValues_FallsBackToAllValues()
    {
        ClvSegmentClassifier.ComputeCutoff([-20m, -10m, 0m], 0.5m).Should().Be(-10m);
    }
}
