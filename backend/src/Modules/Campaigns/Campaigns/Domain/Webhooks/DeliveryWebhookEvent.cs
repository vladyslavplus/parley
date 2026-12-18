using Parley.SharedKernel.Persistence.Entities;

namespace Parley.Campaigns.Domain.Webhooks;

/// <summary>One accepted inbound delivery webhook event, unique per organization and external event id.</summary>
public sealed class DeliveryWebhookEvent : BusinessEntity
{
    /// <summary>Event identifier sent by the provider; unique per organization.</summary>
    public string ExternalEventId { get; set; } = string.Empty;

    /// <summary><see cref="DeliveryWebhookEventTypes"/> value.</summary>
    public string EventType { get; set; } = string.Empty;

    /// <summary>Normalized address the event applies to.</summary>
    public string EmailNormalized { get; set; } = string.Empty;

    /// <summary>Instant the receiver accepted the event, UTC.</summary>
    public DateTime ReceivedAt { get; set; }
}
