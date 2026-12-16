namespace Parley.Campaigns.Domain.Attribution;

/// <summary>The cumulative daily series and the score deciles of a campaign result.</summary>
public sealed record CampaignResultCharts(
    IReadOnlyList<CampaignResultChartPoint> Series,
    IReadOnlyList<CampaignResultChartDecile> Deciles);
