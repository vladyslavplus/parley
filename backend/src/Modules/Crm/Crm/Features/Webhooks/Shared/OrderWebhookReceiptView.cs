namespace Parley.Crm.Features.Webhooks.Shared;

/// <summary>Outcome of an inbound order webhook request.</summary>
/// <param name="OrderId">The recorded order, or the existing order on a replay.</param>
/// <param name="Duplicate">True when an order with the same external reference already existed.</param>
public sealed record OrderWebhookReceiptView(Guid OrderId, bool Duplicate);
