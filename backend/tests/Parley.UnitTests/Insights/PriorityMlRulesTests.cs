using AwesomeAssertions;
using Parley.Insights.Contracts.Rfm;
using Parley.Insights.Domain.Priority;
using Xunit;

namespace Parley.UnitTests.Insights;

/// <summary>The ML mode of the priority rule: normalized ranks, the do-not-disturb caution, the reasons and the status.</summary>
public sealed class PriorityMlRulesTests
{
    private static readonly IReadOnlyDictionary<string, decimal> Weights = new Dictionary<string, decimal>
    {
        [RfmSegmentNames.AtRisk] = 90m,
        [RfmSegmentNames.Champions] = 60m,
    };

    private static readonly PriorityMlOptions Options = new(0.7m, 0.3m, 0.20m, Weights, 15m, 10m);

    private static readonly PriorityFacts NoFacts = new(false, false);

    [Fact]
    public void ScoreMl_KeepsADoNotDisturbContactOnTheList_WithTheLowestValueAndACaution()
    {
        var score = PriorityRules.ScoreMl(
            RfmSegmentNames.AtRisk, null, NoFacts, 0.9m, PriorityUpliftSegments.DoNotDisturb, 1m, 0m, 500m, 900m, Options);
        var ranked = PriorityRules.ScoreMl(
            RfmSegmentNames.AtRisk, null, NoFacts, 0.1m, PriorityUpliftSegments.Persuadable, 1m, 0.5m, 100m, 500m, Options);

        score.Value.Should().Be(0m, "the caution contact ranks below every contact with a positive value");
        score.ReasonCodes.Should().Contain(PriorityReasons.DoNotDisturb);
        score.SuggestedAction.Should().Be(PrioritySuggestedActions.Hold, "a caution is never a call or a win-back");
        ranked.Value.Should().BeGreaterThan(score.Value);
    }

    [Fact]
    public void ScoreMl_ADoNotDisturbContactWithADueTask_StillHolds()
    {
        var score = PriorityRules.ScoreMl(
            RfmSegmentNames.AtRisk,
            null,
            new PriorityFacts(HasDueTask: true, HasStaleDeal: true),
            0.9m,
            PriorityUpliftSegments.DoNotDisturb,
            1m,
            0m,
            500m,
            900m,
            Options);

        score.SuggestedAction.Should().Be(PrioritySuggestedActions.Hold);
        score.ReasonCodes.Should().NotContain(PriorityReasons.HighExpectedValue);
    }

    [Fact]
    public void ScoreMl_RanksAScoredContactAboveAnUnscoredOneOfTheSameSegment()
    {
        // Largest weight 90: scored 90 * (0.7 * 0.5 + 0.3 * 0.25) = 38.25; unscored 90 * (0 + 0.3 * 0.25) = 6.75.
        var scored = PriorityRules.ScoreMl(
            RfmSegmentNames.Champions, null, NoFacts, 0.2m, PriorityUpliftSegments.Persuadable, 0.25m, 0.5m, 20m, null, Options);
        var unscored = PriorityRules.ScoreMl(
            RfmSegmentNames.Champions, null, NoFacts, 0m, string.Empty, 0.25m, 0m, null, null, Options);

        scored.Value.Should().Be(38.25m);
        unscored.Value.Should().Be(6.75m);
        scored.Value.Should().BeGreaterThan(unscored.Value);
    }

    [Fact]
    public void ScoreMl_NormalizedRanksLetHighExpectedValueOutrankAHighRfmSegment()
    {
        // The at-risk contact has the best RFM rank but the worst expected value; the champion has a mid RFM rank and
        // the best expected value. On raw scales the 90 vs 60 segment gap overwhelmed uplift; normalized ranks let value win.
        var highValueChampion = PriorityRules.ScoreMl(
            RfmSegmentNames.Champions, null, NoFacts, 0.2m, PriorityUpliftSegments.Persuadable, 0.33m, 0.75m, 120m, 400m, Options);
        var lowValueAtRisk = PriorityRules.ScoreMl(
            RfmSegmentNames.AtRisk, null, NoFacts, 0.05m, PriorityUpliftSegments.SureThing, 1m, 0m, -5m, 50m, Options);

        highValueChampion.Value.Should().BeGreaterThan(lowValueAtRisk.Value);
    }

    [Fact]
    public void ScoreMl_AddsTheHighUpliftReasonOnly()
    {
        var score = PriorityRules.ScoreMl(
            RfmSegmentNames.AtRisk, null, NoFacts, 0.25m, PriorityUpliftSegments.Persuadable, 1m, 1m, 10m, null, Options);
        var belowTheMark = PriorityRules.ScoreMl(
            RfmSegmentNames.AtRisk, null, NoFacts, 0.15m, PriorityUpliftSegments.Persuadable, 1m, 1m, 10m, null, Options);

        score.ReasonCodes.Should().Equal([PriorityReasons.UpliftHigh], "the RFM segment is a column, not a reason");
        belowTheMark.ReasonCodes.Should().BeEmpty("the persuadable label is not a reason and 0.15 is below the high mark");
    }

    [Fact]
    public void ScoreMl_AddsTheHighExpectedValueReasonAfterUpliftHigh_WhenExpectedValueAndClvArePositive()
    {
        var score = PriorityRules.ScoreMl(
            RfmSegmentNames.Champions, null, NoFacts, 0.25m, PriorityUpliftSegments.Persuadable, 0.5m, 1m, 120m, 400m, Options);
        var noExpectedValue = PriorityRules.ScoreMl(
            RfmSegmentNames.Champions, null, NoFacts, 0.25m, PriorityUpliftSegments.Persuadable, 0.5m, 1m, -1m, 400m, Options);
        var noClv = PriorityRules.ScoreMl(
            RfmSegmentNames.Champions, null, NoFacts, 0.25m, PriorityUpliftSegments.Persuadable, 0.5m, 1m, 120m, null, Options);

        score.ReasonCodes.Should().Equal([PriorityReasons.UpliftHigh, PriorityReasons.HighExpectedValue]);
        noExpectedValue.ReasonCodes.Should().Equal([PriorityReasons.UpliftHigh]);
        noClv.ReasonCodes.Should().Equal([PriorityReasons.UpliftHigh]);
    }

    [Fact]
    public void ScoreMl_AddsTheCrmBonusesToTheValue()
    {
        var plain = PriorityRules.ScoreMl(
            RfmSegmentNames.Champions, null, NoFacts, 0.1m, PriorityUpliftSegments.SureThing, 0.5m, 0.5m, 10m, null, Options)!;
        var withTask = PriorityRules.ScoreMl(
            RfmSegmentNames.Champions,
            null,
            new PriorityFacts(HasDueTask: true, HasStaleDeal: false),
            0.1m,
            PriorityUpliftSegments.SureThing,
            0.5m,
            0.5m,
            10m,
            null,
            Options)!;

        (withTask.Value - plain.Value).Should().Be(Options.TaskDueBonus);
    }

    [Theory]
    [InlineData(true, true, "ready")]
    [InlineData(true, false, "no_scores")]
    [InlineData(false, true, "disabled")]
    public void Resolve_ReportsWhyTheListIsInItsMode(bool mlEnabled, bool hasRun, string expected) =>
        PriorityMlStatus.Resolve(mlEnabled, "crm_uplift-v1", hasRun).Should().Be(expected);

    [Fact]
    public void Resolve_ReportsNoModelWhenNoVersionIsAvailable()
    {
        PriorityMlStatus.Resolve(mlEnabled: true, activeUpliftVersion: null, hasCompletedUpliftRun: true)
            .Should().Be(PriorityMlStatus.NoModel);
    }
}
