using System.Text.Json.Serialization;

namespace Parley.Insights.Features.Scoring.Client;

/// <summary>
/// One CLV score of the response. <c>clv_low</c> and <c>clv_high</c> are the 95% parameter-uncertainty bounds; they are null
/// for a model that does not publish them. <c>is_cold_start</c> is true when spend uses the population prior.
/// </summary>
public sealed record ClvScoreItemResponse(
    [property: JsonPropertyName("subject_id")] string SubjectId,
    [property: JsonPropertyName("clv")] decimal Clv,
    [property: JsonPropertyName("p_alive")] decimal PAlive,
    [property: JsonPropertyName("expected_purchases")] decimal ExpectedPurchases,
    [property: JsonPropertyName("expected_avg_value")] decimal ExpectedAvgValue,
    [property: JsonPropertyName("horizon_days")] int HorizonDays,
    [property: JsonPropertyName("is_cold_start")] bool IsColdStart = false,
    [property: JsonPropertyName("clv_low")] decimal? ClvLow = null,
    [property: JsonPropertyName("clv_high")] decimal? ClvHigh = null);
