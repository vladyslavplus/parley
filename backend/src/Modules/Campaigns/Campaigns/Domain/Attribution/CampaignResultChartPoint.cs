namespace Parley.Campaigns.Domain.Attribution;

/// <summary>One day of the cumulative conversion and lift series of a campaign.</summary>
public sealed record CampaignResultChartPoint(
    int Day,
    DateOnly Date,
    long TreatmentConversions,
    long HoldoutConversions,
    double TreatmentRate,
    double HoldoutRate,
    double Lift,
    double LiftCiLow,
    double LiftCiHigh);
