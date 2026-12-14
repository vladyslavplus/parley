namespace Parley.Insights.Options;

/// <summary>
/// Settings of the order-driven refresh of the RFM snapshot and priority list. Bind to the <c>Insights:Refresh</c> section.
/// </summary>
public sealed class InsightsRefreshOptions
{
    public const string SectionName = "Insights:Refresh";

    /// <summary>Longest a refresh waits after the latest order change before it is queued, so a burst of orders causes one refresh.</summary>
    public static readonly TimeSpan MaximumDebounce = TimeSpan.FromHours(1);

    /// <summary>Default of <see cref="Debounce"/>.</summary>
    public static readonly TimeSpan DefaultDebounce = TimeSpan.FromMinutes(2);

    /// <summary>Quiet time after the latest order change before the organization is refreshed: zero to one hour.</summary>
    public TimeSpan Debounce { get; set; } = DefaultDebounce;
}
