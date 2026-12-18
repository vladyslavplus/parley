namespace Parley.Campaigns.Features.Webhooks.Shared;

/// <summary>Outcome of an inbound delivery webhook request.</summary>
/// <param name="SuppressionId">The suppression matching the event address, or null when a duplicate event has none.</param>
/// <param name="Duplicate">True when an event with the same external event id was already accepted.</param>
/// <param name="Created">True when this request created a new suppression.</param>
public sealed record DeliveryWebhookReceiptView(Guid? SuppressionId, bool Duplicate, bool Created);
