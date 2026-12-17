using System.Text.Json.Serialization;

namespace Parley.Insights.Features.Scoring.Client;

/// <summary>Response of <c>POST /fit/clv</c>: the registered organization-owned model and the fit diagnostics.</summary>
public sealed record ClvFitResponse(
    [property: JsonPropertyName("model")] ScoringModelEntryResponse Model,
    [property: JsonPropertyName("diagnostics")] ClvFitDiagnosticsResponse Diagnostics);
