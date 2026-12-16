namespace Parley.Campaigns.Domain.Attribution;

/// <summary>Constants of the campaign result charts.</summary>
public static class CampaignChartConstants
{
    public const int DecileCount = 10;

    /// <summary>Fewest scored targeted recipients for which deciles are reported.</summary>
    public const int MinimumScoredRecipientsForDeciles = 10;

    /// <summary>Decimal places kept for the mean score of a decile.</summary>
    public const int ScoreMeanDecimals = 6;
}
