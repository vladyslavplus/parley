using System.Text.Json.Serialization;

namespace Parley.Insights.Features.Scoring.Client;

/// <summary>Response of <c>GET /models/{version}/evaluation</c>: the quality report of a trained uplift model.</summary>
public sealed record ModelEvaluationResponse(
    [property: JsonPropertyName("model_version")] string ModelVersion,
    [property: JsonPropertyName("learner")] string Learner,
    [property: JsonPropertyName("split")] string Split,
    [property: JsonPropertyName("rows")] int Rows,
    [property: JsonPropertyName("data_kind")] string DataKind,
    [property: JsonPropertyName("scenario")] string Scenario,
    [property: JsonPropertyName("metrics")] IReadOnlyList<EvaluationMetricResponse> Metrics,
    [property: JsonPropertyName("curves")] EvaluationCurvesResponse Curves,
    [property: JsonPropertyName("deciles")] IReadOnlyList<EvaluationDecileResponse> Deciles);
