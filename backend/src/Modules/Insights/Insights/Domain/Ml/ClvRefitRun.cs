using Parley.SharedKernel.Persistence.Entities;

namespace Parley.Insights.Domain.Ml;

/// <summary>
/// One per-organization CLV refit run: queued by the API, executed by the background runner against the organization's own
/// anonymized order summaries, and ended completed with the new model version or failed with a stable code.
/// </summary>
public sealed class ClvRefitRun : BusinessEntity
{
    public string Status { get; set; } = string.Empty;

    /// <summary>The user who requested the refit; null for a system start.</summary>
    public Guid? StartedBy { get; set; }

    /// <summary>The registered model version the completed run produced; null until completion.</summary>
    public string? ModelVersion { get; set; }

    public int CustomersUsed { get; set; }

    public int RepeatCustomersUsed { get; set; }

    public string? ErrorCode { get; set; }

    public DateTime? StartedAt { get; set; }

    public DateTime? CompletedAt { get; set; }
}
