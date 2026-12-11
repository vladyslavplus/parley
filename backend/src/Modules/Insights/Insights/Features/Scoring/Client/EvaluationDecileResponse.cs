using System.Text.Json.Serialization;

namespace Parley.Insights.Features.Scoring.Client;

/// <summary>One decile of a model evaluation; decile 1 holds the highest predicted uplift.</summary>
public sealed record EvaluationDecileResponse(
    [property: JsonPropertyName("decile")] int Decile,
    [property: JsonPropertyName("rows")] int Rows,
    [property: JsonPropertyName("predicted_uplift")] double PredictedUplift,
    [property: JsonPropertyName("true_uplift")] double? TrueUplift,
    [property: JsonPropertyName("observed_uplift")] double? ObservedUplift,
    [property: JsonPropertyName("ci_low")] double? CiLow,
    [property: JsonPropertyName("ci_high")] double? CiHigh);
