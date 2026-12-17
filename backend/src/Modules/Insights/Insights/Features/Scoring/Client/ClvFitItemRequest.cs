using System.Text.Json.Serialization;

namespace Parley.Insights.Features.Scoring.Client;

/// <summary>One anonymized customer summary of a per-organization CLV fit request.</summary>
public sealed record ClvFitItemRequest(
    [property: JsonPropertyName("frequency")] int Frequency,
    [property: JsonPropertyName("recency_days_since_first")] int RecencyDaysSinceFirst,
    [property: JsonPropertyName("tenure_days")] int TenureDays,
    [property: JsonPropertyName("monetary_value")] decimal MonetaryValue);
