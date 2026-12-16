namespace Parley.Insights.Contracts.Clv;

/// <summary>CLV segment names (value × probability alive quadrants). Stored as lowercase text.</summary>
public static class ClvSegmentNames
{
    public const string HighValueActive = "high_value_active";

    public const string HighValueAtRisk = "high_value_at_risk";

    public const string LowValueActive = "low_value_active";

    public const string LowValueAtRisk = "low_value_at_risk";

    /// <summary>Every CLV segment name, in quadrant order: high value first, active before at risk.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        HighValueActive, HighValueAtRisk, LowValueActive, LowValueAtRisk,
    ];
}
