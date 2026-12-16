namespace Parley.Campaigns.Domain.Attribution;

/// <summary>One targeted recipient and its outcome, as the campaign result charts read them.</summary>
public sealed record CampaignResultChartRecipient(
    string Arm,
    decimal? ScoreValue,
    int? RankInAudience,
    Guid ContactId,
    bool Converted,
    DateTime? FirstConversionAtUtc);
