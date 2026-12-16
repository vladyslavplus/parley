using Parley.Campaigns.Domain.Attribution;

namespace Parley.Campaigns.Features.Campaigns.Results;

/// <summary>
/// The result charts of a campaign. <c>HasResults</c> is false before the first attribution computed a result, in which
/// case both lists are empty. <c>WindowClosed</c> says whether the stored result was computed at or after the window end.
/// </summary>
public sealed record CampaignResultChartsView(
    Guid CampaignId,
    bool HasResults,
    bool WindowClosed,
    string? ScoreKind,
    IReadOnlyList<CampaignResultChartPoint> Series,
    IReadOnlyList<CampaignResultChartDecile> Deciles);
