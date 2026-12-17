namespace Parley.Insights.Domain.Ml;

/// <summary>
/// A trained model version in the shared registry. Platform rows have no organization; a tenant-trained model carries its
/// owning organization and is visible to that tenant only. Not tenant-filtered by EF: readers apply the visibility rule.
/// </summary>
public sealed class ModelVersion
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>Owning organization of a tenant-trained model; null for a platform model.</summary>
    public Guid? OrganizationId { get; set; }

    public string ModelName { get; set; } = string.Empty;

    public string Version { get; set; } = string.Empty;

    public string Kind { get; set; } = string.Empty;

    public int FeatureSchemaVersion { get; set; }

    public string Provenance { get; set; } = string.Empty;

    public DateTime TrainedAt { get; set; }

    public string Metrics { get; set; } = "{}";

    /// <summary>
    /// Segment thresholds of an uplift manifest as the service reported them; null for a model without them or an older
    /// service that does not publish the field.
    /// </summary>
    public string? SegmentRules { get; set; }

    /// <summary>The uplift learner of the model as the service reported it (for example s_learner); null for other kinds.</summary>
    public string? Learner { get; set; }

    /// <summary>
    /// True when the last successful sync reported the version as the service default of its kind. The sync clears the flag on
    /// every other row, so at most one version per kind carries it.
    /// </summary>
    public bool IsServiceDefault { get; set; }

    /// <summary>When the last successful sync saw this version. Rows older than that are history only.</summary>
    public DateTime SyncedAt { get; set; }

    /// <summary>True when the last successful sync reported the version as available; only such rows are scored with.</summary>
    public bool IsAvailable { get; set; } = true;
}
