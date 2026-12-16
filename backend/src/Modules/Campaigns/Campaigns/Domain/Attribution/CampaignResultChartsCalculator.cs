using Parley.Campaigns.Domain.Lift;
using Parley.Campaigns.Domain.Recipients;

namespace Parley.Campaigns.Domain.Attribution;

/// <summary>
/// Pure computation of the campaign result charts from the targeted recipients and their outcomes. The cumulative daily
/// series counts conversions inside <c>(started_at, started_at + window]</c> and reuses
/// <see cref="LiftCalculator.NewcombeWilson"/>; the deciles rank scored targeted recipients from highest to lowest score
/// and report per-arm rates and lift, with null lift when an arm is empty in the decile.
/// </summary>
public static class CampaignResultChartsCalculator
{
    public static CampaignResultCharts Compute(
        DateTime startedAtUtc,
        int attributionWindowDays,
        DateTime nowUtc,
        bool windowClosed,
        double zAlpha,
        IReadOnlyList<CampaignResultChartRecipient> recipients)
    {
        ArgumentNullException.ThrowIfNull(recipients);
        var started = DateTime.SpecifyKind(startedAtUtc, DateTimeKind.Utc);
        var now = DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc);
        return new CampaignResultCharts(
            BuildSeries(started, attributionWindowDays, now, windowClosed, zAlpha, recipients),
            BuildDeciles(recipients, zAlpha));
    }

    private static IReadOnlyList<CampaignResultChartPoint> BuildSeries(
        DateTime started,
        int attributionWindowDays,
        DateTime now,
        bool windowClosed,
        double zAlpha,
        IReadOnlyList<CampaignResultChartRecipient> recipients)
    {
        var treatmentTargeted = recipients.LongCount(recipient => recipient.Arm == HoldoutArms.Treatment);
        var holdoutTargeted = recipients.LongCount(recipient => recipient.Arm == HoldoutArms.Holdout);
        if (treatmentTargeted == 0 || holdoutTargeted == 0 || attributionWindowDays <= 0)
        {
            return [];
        }

        int totalDays;
        if (windowClosed)
        {
            totalDays = attributionWindowDays;
        }
        else if (now <= started)
        {
            totalDays = 1;
        }
        else
        {
            totalDays = Math.Clamp((int)Math.Ceiling((now - started).TotalDays), 1, attributionWindowDays);
        }

        var treatmentByDay = new long[attributionWindowDays + 1];
        var holdoutByDay = new long[attributionWindowDays + 1];
        var windowEnd = started.AddDays(attributionWindowDays);
        foreach (var recipient in recipients)
        {
            if (!recipient.Converted || recipient.FirstConversionAtUtc is not { } conversionValue)
            {
                continue;
            }

            var conversionAt = DateTime.SpecifyKind(conversionValue, DateTimeKind.Utc);
            if (conversionAt <= started || conversionAt > windowEnd)
            {
                continue;
            }

            var day = Math.Clamp((int)Math.Ceiling((conversionAt - started).TotalDays), 1, attributionWindowDays);
            if (day > totalDays)
            {
                continue;
            }

            if (recipient.Arm == HoldoutArms.Treatment)
            {
                treatmentByDay[day]++;
            }
            else if (recipient.Arm == HoldoutArms.Holdout)
            {
                holdoutByDay[day]++;
            }
        }

        var points = new List<CampaignResultChartPoint>(totalDays);
        long cumulativeTreatment = 0;
        long cumulativeHoldout = 0;
        for (var day = 1; day <= totalDays; day++)
        {
            cumulativeTreatment += treatmentByDay[day];
            cumulativeHoldout += holdoutByDay[day];
            var lift = LiftCalculator.NewcombeWilson(
                new LiftArm(treatmentTargeted, cumulativeTreatment, 0),
                new LiftArm(holdoutTargeted, cumulativeHoldout, 0),
                zAlpha)!.Value;
            points.Add(new CampaignResultChartPoint(
                day,
                DateOnly.FromDateTime(started.AddDays(day)),
                cumulativeTreatment,
                cumulativeHoldout,
                LiftCalculator.Rate(cumulativeTreatment, treatmentTargeted)!.Value,
                LiftCalculator.Rate(cumulativeHoldout, holdoutTargeted)!.Value,
                lift.Lift,
                lift.Low,
                lift.High));
        }

        return points;
    }

    private static IReadOnlyList<CampaignResultChartDecile> BuildDeciles(
        IReadOnlyList<CampaignResultChartRecipient> recipients,
        double zAlpha)
    {
        var scoredCount = recipients.Count(recipient => recipient.ScoreValue is not null);
        if (scoredCount < CampaignChartConstants.MinimumScoredRecipientsForDeciles)
        {
            return [];
        }

        var ordered = recipients
            .Where(recipient => recipient.ScoreValue is not null)
            .OrderByDescending(recipient => recipient.ScoreValue!.Value)
            .ThenBy(recipient => recipient.RankInAudience ?? int.MaxValue)
            .ThenBy(recipient => recipient.ContactId)
            .ToList();

        var deciles = new List<CampaignResultChartDecile>(CampaignChartConstants.DecileCount);
        for (var decile = 1; decile <= CampaignChartConstants.DecileCount; decile++)
        {
            var start = ((decile - 1) * ordered.Count) / CampaignChartConstants.DecileCount;
            var end = (decile * ordered.Count) / CampaignChartConstants.DecileCount;
            decimal scoreMin = decimal.MaxValue;
            decimal scoreMax = decimal.MinValue;
            decimal scoreSum = 0m;
            long treatmentCount = 0;
            long treatmentConversions = 0;
            long holdoutCount = 0;
            long holdoutConversions = 0;
            for (var index = start; index < end; index++)
            {
                var recipient = ordered[index];
                var score = recipient.ScoreValue!.Value;
                if (score < scoreMin)
                {
                    scoreMin = score;
                }

                if (score > scoreMax)
                {
                    scoreMax = score;
                }

                scoreSum += score;
                if (recipient.Arm == HoldoutArms.Treatment)
                {
                    treatmentCount++;
                    treatmentConversions += recipient.Converted ? 1 : 0;
                }
                else if (recipient.Arm == HoldoutArms.Holdout)
                {
                    holdoutCount++;
                    holdoutConversions += recipient.Converted ? 1 : 0;
                }
            }

            var count = end - start;
            var scoreMean = Math.Round((double)(scoreSum / count), CampaignChartConstants.ScoreMeanDecimals);
            var treatmentRate = LiftCalculator.Rate(treatmentConversions, treatmentCount);
            var holdoutRate = LiftCalculator.Rate(holdoutConversions, holdoutCount);
            var lift = LiftCalculator.NewcombeWilson(
                new LiftArm(treatmentCount, treatmentConversions, 0),
                new LiftArm(holdoutCount, holdoutConversions, 0),
                zAlpha);
            deciles.Add(new CampaignResultChartDecile(
                decile,
                scoreMin,
                scoreMax,
                scoreMean,
                treatmentCount,
                treatmentConversions,
                treatmentRate,
                holdoutCount,
                holdoutConversions,
                holdoutRate,
                lift?.Lift,
                lift?.Low,
                lift?.High));
        }

        return deciles;
    }
}
