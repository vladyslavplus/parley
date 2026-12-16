namespace Parley.Campaigns.Domain.Attribution;

/// <summary>One score decile of the targeted recipients, decile 1 holding the highest scores.</summary>
public sealed record CampaignResultChartDecile(
    int Decile,
    decimal? ScoreMin,
    decimal? ScoreMax,
    double? ScoreMean,
    long TreatmentCount,
    long TreatmentConversions,
    double? TreatmentRate,
    long HoldoutCount,
    long HoldoutConversions,
    double? HoldoutRate,
    double? Lift,
    double? LiftCiLow,
    double? LiftCiHigh);
