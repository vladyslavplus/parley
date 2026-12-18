namespace Parley.Campaigns.Features.Webhooks.Receive;

/// <summary>Body of an inbound delivery webhook request. Every field is nullable so missing values are validated uniformly.</summary>
public sealed record DeliveryWebhookPayload
{
    public string? EventId { get; init; }

    public string? EventType { get; init; }

    public string? Email { get; init; }

    public DateTimeOffset? OccurredAt { get; init; }
}
