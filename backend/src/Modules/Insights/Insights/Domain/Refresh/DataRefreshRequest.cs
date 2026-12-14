namespace Parley.Insights.Domain.Refresh;

/// <summary>
/// A pending refresh of an organization's RFM snapshot and priority list, requested when its orders change. One row per
/// organization: a burst of orders moves <see cref="RequestedAt"/> forward instead of queueing one refresh per order.
/// The refresh stamps <see cref="ProcessedAt"/> with the request instant it read at its start, so changes that arrive while it
/// runs stay pending for the next sweep.
/// </summary>
public sealed class DataRefreshRequest
{
    public Guid OrganizationId { get; set; }

    /// <summary>Instant of the latest order change, UTC.</summary>
    public DateTime RequestedAt { get; set; }

    /// <summary>The request instant the last completed refresh read; null before the first refresh.</summary>
    public DateTime? ProcessedAt { get; set; }
}
