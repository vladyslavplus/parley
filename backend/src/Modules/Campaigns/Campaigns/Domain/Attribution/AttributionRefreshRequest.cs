namespace Parley.Campaigns.Domain.Attribution;

/// <summary>
/// A pending attribution run of a completed campaign, requested when an order inside its attribution window is recorded or
/// cancelled. One row per campaign; the sweep queues a refresh job after the debounce, and the job stamps <see cref="ProcessedAt"/> with the
/// request instant it read once its run succeeds, so an order that arrives during the run stays pending.
/// </summary>
public sealed class AttributionRefreshRequest
{
    public Guid CampaignId { get; set; }

    public Guid OrganizationId { get; set; }

    /// <summary>Instant of the latest order change inside the window, UTC.</summary>
    public DateTime RequestedAt { get; set; }

    /// <summary>The request instant the sweep last queued; null before the first run.</summary>
    public DateTime? ProcessedAt { get; set; }
}
