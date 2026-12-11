using System.Text.Json.Serialization;

namespace Parley.Insights.Features.Scoring.Client;

/// <summary>One point of an evaluation curve. <c>perfect</c> is null when the true effect is unknown.</summary>
public sealed record EvaluationCurvePointResponse(
    [property: JsonPropertyName("share")] double Share,
    [property: JsonPropertyName("model")] double Model,
    [property: JsonPropertyName("random")] double Random,
    [property: JsonPropertyName("perfect")] double? Perfect);
