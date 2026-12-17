using System.Text.Json;
using System.Text.Json.Serialization;

namespace Parley.Insights.Features.Scoring.Client;

/// <summary>
/// One model of the registry, as the service reports it. <c>segment_rules</c> carries the uplift segment thresholds of the
/// manifest; it is absent or null for other models and for a service that does not publish it. <c>learner</c> names the
/// uplift learner (null for other kinds); <c>is_default</c> is true for the one model per kind the service scores with by default.
/// <c>organization_id</c> is the owning organization of a tenant-trained model and null for platform models.
/// </summary>
public sealed record ScoringModelEntryResponse(
    [property: JsonPropertyName("model_name")] string ModelName,
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("feature_schema_version")] int FeatureSchemaVersion,
    [property: JsonPropertyName("provenance")] string Provenance,
    [property: JsonPropertyName("trained_at")] string TrainedAt,
    [property: JsonPropertyName("metrics")] JsonElement Metrics,
    [property: JsonPropertyName("segment_rules")] JsonElement? SegmentRules,
    [property: JsonPropertyName("learner")] string? Learner,
    [property: JsonPropertyName("is_default")] bool IsDefault,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("error_code")] string? ErrorCode,
    [property: JsonPropertyName("organization_id")] Guid? OrganizationId = null);
