using AwesomeAssertions;
using Parley.Insights.Domain.Priority;
using Xunit;

namespace Parley.UnitTests.Insights;

/// <summary>Mid-rank percentile normalization over an organization's contacts.</summary>
public sealed class RankNormalizerTests
{
    [Fact]
    public void Normalize_EmptyInput_ReturnsEmpty()
    {
        RankNormalizer.Normalize([]).Should().BeEmpty();
    }

    [Fact]
    public void Normalize_SingleContact_ReturnsTheMiddlePercentile()
    {
        var id = Guid.NewGuid();

        var result = RankNormalizer.Normalize([(id, 42m)]);

        result.Should().ContainSingle();
        result[id].Should().Be(0.5m);
    }

    [Fact]
    public void Normalize_DistinctValues_SpreadFromOneSixthToFiveSixths()
    {
        var low = Guid.NewGuid();
        var middle = Guid.NewGuid();
        var high = Guid.NewGuid();

        var result = RankNormalizer.Normalize([(high, 30m), (low, 10m), (middle, 20m)]);

        result[low].Should().Be(1m / 6m);
        result[middle].Should().Be(0.5m);
        result[high].Should().Be(5m / 6m);
    }

    [Fact]
    public void Normalize_TiedValues_ShareTheAverageRank()
    {
        var low = Guid.NewGuid();
        var tiedFirst = Guid.NewGuid();
        var tiedSecond = Guid.NewGuid();
        var high = Guid.NewGuid();

        var result = RankNormalizer.Normalize([(low, 10m), (tiedFirst, 20m), (tiedSecond, 20m), (high, 40m)]);

        result[low].Should().Be(1m / 8m);
        result[tiedFirst].Should().Be(0.5m, "positions 1 and 2 average to 1.5, plus half a step, over 4");
        result[tiedSecond].Should().Be(0.5m);
        result[high].Should().Be(7m / 8m);
    }

    [Fact]
    public void Normalize_AllValuesTied_ReturnsTheMiddlePercentileForEveryone()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();

        var result = RankNormalizer.Normalize([(first, 5m), (second, 5m)]);

        result[first].Should().Be(0.5m);
        result[second].Should().Be(0.5m);
    }

    [Fact]
    public void Normalize_AlwaysStaysStrictlyBetweenZeroAndOne()
    {
        var entries = Enumerable.Range(0, 20)
            .Select(index => (Guid.NewGuid(), Value: (decimal)((index * 37) % 11)))
            .ToList();

        var result = RankNormalizer.Normalize(entries);

        result.Should().HaveCount(entries.Count);
        result.Values.Should().OnlyContain(value => value > 0m && value < 1m);
    }
}
