using AwesomeAssertions;
using Parley.Campaigns.Domain.Attribution;
using Parley.Campaigns.Domain.Lift;
using Parley.Campaigns.Domain.Recipients;
using Xunit;

namespace Parley.UnitTests.Campaigns.Attribution;

public sealed class CampaignResultChartsCalculatorTests
{
    private static readonly DateTime StartedAt = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private const int WindowDays = 10;

    private const double ZAlpha = 1.959963984540054;

    private const double ZBeta = 0.8416212335729143;

    [Fact]
    public void Compute_ProducesAMonotonicCumulativeSeriesInsideTheWindow()
    {
        var recipients = new[]
        {
            Recipient(HoldoutArms.Treatment, converted: true, StartedAt.AddHours(12), id: 1),
            Recipient(HoldoutArms.Treatment, converted: true, StartedAt.AddDays(2).AddHours(3), id: 2),
            Recipient(HoldoutArms.Holdout, converted: true, StartedAt.AddDays(1).AddHours(12), id: 3),
            Recipient(HoldoutArms.Holdout, converted: false, null, id: 4),
            Recipient(HoldoutArms.Treatment, converted: true, StartedAt, id: 5),
            Recipient(HoldoutArms.Treatment, converted: true, StartedAt.AddDays(WindowDays).AddSeconds(1), id: 6),
        };

        var charts = CampaignResultChartsCalculator.Compute(StartedAt, WindowDays, StartedAt.AddDays(WindowDays), windowClosed: true, ZAlpha, recipients);

        charts.Series.Should().HaveCount(WindowDays);
        charts.Series.Select(point => point.Day).Should().Equal(Enumerable.Range(1, WindowDays));
        charts.Series.Select(point => point.Date).Should().Equal(Enumerable.Range(1, WindowDays).Select(day => DateOnly.FromDateTime(StartedAt.AddDays(day))));
        charts.Series.Select(point => point.TreatmentConversions).Should().Equal(1, 1, 2, 2, 2, 2, 2, 2, 2, 2);
        charts.Series.Select(point => point.HoldoutConversions).Should().Equal(0, 1, 1, 1, 1, 1, 1, 1, 1, 1);
        charts.Series[0].TreatmentRate.Should().BeApproximately(0.25, 1e-12);
        charts.Series[0].HoldoutRate.Should().BeApproximately(0.0, 1e-12);
        charts.Series.Select(point => point.TreatmentConversions).Should().BeInAscendingOrder();
        charts.Series.Select(point => point.HoldoutConversions).Should().BeInAscendingOrder();
    }

    [Fact]
    public void Compute_FinalDayLiftAndIntervalMatchLiftCalculator()
    {
        var recipients = new List<CampaignResultChartRecipient>();
        var contact = 1;
        for (var index = 0; index < 5; index++, contact++)
        {
            recipients.Add(Recipient(
                HoldoutArms.Treatment,
                converted: index < 3,
                index < 3 ? StartedAt.AddDays(1 + index) : null,
                contact));
        }

        for (var index = 0; index < 5; index++, contact++)
        {
            recipients.Add(Recipient(
                HoldoutArms.Holdout,
                converted: index < 1,
                index < 1 ? StartedAt.AddDays(2) : null,
                contact));
        }

        var charts = CampaignResultChartsCalculator.Compute(StartedAt, WindowDays, StartedAt.AddDays(WindowDays), windowClosed: true, ZAlpha, recipients);
        var last = charts.Series[^1];
        var expected = LiftCalculator.Analyze(
            new LiftArm(5, 3, 0),
            new LiftArm(5, 1, 0),
            5000,
            ZAlpha,
            ZBeta);

        last.TreatmentConversions.Should().Be(3);
        last.HoldoutConversions.Should().Be(1);
        last.Lift.Should().BeApproximately(expected.Lift!.Value, 1e-12);
        last.LiftCiLow.Should().BeApproximately(expected.CiLow!.Value, 1e-12);
        last.LiftCiHigh.Should().BeApproximately(expected.CiHigh!.Value, 1e-12);
    }

    [Fact]
    public void Compute_DecilesRankTheHighestScoresFirst()
    {
        var recipients = Enumerable.Range(1, 20)
            .Select(index => Recipient(
                index % 2 == 0 ? HoldoutArms.Treatment : HoldoutArms.Holdout,
                converted: index >= 19,
                index >= 19 ? StartedAt.AddDays(1) : null,
                id: index,
                score: index))
            .ToList();

        var charts = CampaignResultChartsCalculator.Compute(StartedAt, WindowDays, StartedAt.AddDays(WindowDays), windowClosed: true, ZAlpha, recipients);

        charts.Deciles.Should().HaveCount(CampaignChartConstants.DecileCount);
        var top = charts.Deciles[0];
        top.Decile.Should().Be(1);
        top.ScoreMin.Should().Be(19m);
        top.ScoreMax.Should().Be(20m);
        top.ScoreMean.Should().BeApproximately(19.5, 1e-12);
        var bottom = charts.Deciles[^1];
        bottom.Decile.Should().Be(10);
        bottom.ScoreMin.Should().Be(1m);
        bottom.ScoreMax.Should().Be(2m);
        bottom.ScoreMean.Should().BeApproximately(1.5, 1e-12);
        charts.Deciles.Select(decile => decile.ScoreMax).Should().BeInDescendingOrder();
    }

    [Fact]
    public void Compute_DecileWithAnEmptyArmReportsNullLiftAndInterval()
    {
        var recipients = Enumerable.Range(0, 10)
            .Select(index => Recipient(
                index == 0 ? HoldoutArms.Treatment : HoldoutArms.Holdout,
                converted: index == 0,
                index == 0 ? StartedAt.AddDays(1) : null,
                id: index + 1,
                score: 100 - (index * 10)))
            .ToList();

        var charts = CampaignResultChartsCalculator.Compute(StartedAt, WindowDays, StartedAt.AddDays(WindowDays), windowClosed: true, ZAlpha, recipients);

        charts.Deciles.Should().HaveCount(10);
        var treatmentOnly = charts.Deciles[0];
        treatmentOnly.TreatmentCount.Should().Be(1);
        treatmentOnly.HoldoutCount.Should().Be(0);
        treatmentOnly.TreatmentRate.Should().Be(1.0);
        treatmentOnly.HoldoutRate.Should().BeNull();
        treatmentOnly.Lift.Should().BeNull();
        treatmentOnly.LiftCiLow.Should().BeNull();
        treatmentOnly.LiftCiHigh.Should().BeNull();

        var holdoutOnly = charts.Deciles[^1];
        holdoutOnly.TreatmentCount.Should().Be(0);
        holdoutOnly.HoldoutCount.Should().Be(1);
        holdoutOnly.TreatmentRate.Should().BeNull();
        holdoutOnly.Lift.Should().BeNull();
    }

    [Fact]
    public void Compute_FewerThanTenScoredRecipients_ReturnsEmptyDeciles()
    {
        var recipients = Enumerable.Range(1, 9)
            .Select(index => Recipient(
                index % 2 == 0 ? HoldoutArms.Treatment : HoldoutArms.Holdout,
                converted: index == 1,
                index == 1 ? StartedAt.AddDays(1) : null,
                id: index,
                score: index))
            .ToList();

        var charts = CampaignResultChartsCalculator.Compute(StartedAt, WindowDays, StartedAt.AddDays(WindowDays), windowClosed: true, ZAlpha, recipients);

        charts.Deciles.Should().BeEmpty();
        charts.Series.Should().NotBeEmpty();
    }

    private static CampaignResultChartRecipient Recipient(
        string arm,
        bool converted,
        DateTime? conversionAt,
        int id,
        decimal? score = null) => new(
        arm,
        score,
        id,
        new Guid(id, 0, 0, new byte[8]),
        converted,
        conversionAt);
}
