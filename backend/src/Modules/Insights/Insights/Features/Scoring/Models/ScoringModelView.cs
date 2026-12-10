using System.Text.Json;

namespace Parley.Insights.Features.Scoring.Models;

/// <summary>
/// One registry entry. The metrics are the evaluation numbers of the model's manifest, as the service reports them.
/// <c>SegmentRules</c> are the uplift segment thresholds of the manifest; null for a model without them. <c>Learner</c> is the
/// uplift learner (null for other kinds). <c>IsDefault</c> is true for the version the scoring service uses by default.
/// <c>IsAvailable</c> is false for a row the last successful sync no longer saw: it stays as history and can never be used.
/// </summary>
public sealed record ScoringModelView(
    string ModelName,
    string Version,
    string Kind,
    int FeatureSchemaVersion,
    string Provenance,
    DateTime TrainedAt,
    DateTime SyncedAt,
    JsonElement Metrics,
    JsonElement? SegmentRules,
    string? Learner,
    bool IsDefault,
    bool IsAvailable,
    bool IsActive);
