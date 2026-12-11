using System.Text.Json.Serialization;

namespace Parley.Insights.Features.Scoring.Client;

/// <summary>The Qini and the cumulative uplift curve of a model evaluation.</summary>
public sealed record EvaluationCurvesResponse(
    [property: JsonPropertyName("qini")] EvaluationCurveResponse Qini,
    [property: JsonPropertyName("uplift")] EvaluationCurveResponse Uplift);
