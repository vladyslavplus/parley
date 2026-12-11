using System.Text.Json.Serialization;

namespace Parley.Insights.Features.Scoring.Client;

/// <summary>An evaluation curve: points with the targeted share ascending from 0 to 1.</summary>
public sealed record EvaluationCurveResponse(
    [property: JsonPropertyName("points")] IReadOnlyList<EvaluationCurvePointResponse> Points);
