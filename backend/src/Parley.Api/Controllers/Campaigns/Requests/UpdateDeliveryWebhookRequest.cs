namespace Parley.Api.Controllers.Campaigns.Requests;

/// <summary>Body of the delivery webhook update: whether the receiver accepts signed delivery events.</summary>
public sealed record UpdateDeliveryWebhookRequest(bool Enabled);
