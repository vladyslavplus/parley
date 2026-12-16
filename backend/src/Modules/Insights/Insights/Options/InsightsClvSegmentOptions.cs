namespace Parley.Insights.Options;

/// <summary>Thresholds of the CLV value × alive segments. Bind to <c>Insights:ClvSegments</c>.</summary>
public sealed class InsightsClvSegmentOptions
{
    public const string SectionName = "Insights:ClvSegments";

    /// <summary>Probability alive at or above which a contact counts as active.</summary>
    public decimal AliveThreshold { get; set; } = 0.50m;

    /// <summary>Quantile of the organization's positive CLV values that separates high value from low value.</summary>
    public decimal HighValueQuantile { get; set; } = 0.50m;
}
