using System.Text.Json.Serialization;

namespace Parley.Insights.Features.Scoring.Client;

/// <summary>One metric of a model evaluation. The bounds are percentile bootstrap limits, null when not computed.</summary>
public sealed record EvaluationMetricResponse(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("value")] double? Value,
    [property: JsonPropertyName("ci_low")] double? CiLow,
    [property: JsonPropertyName("ci_high")] double? CiHigh);
