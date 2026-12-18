namespace Parley.Campaigns.Features.Webhooks.Shared;

/// <summary>The delivery webhook configuration and the raw signing secret, returned only when a secret is issued or rotated.</summary>
public sealed record DeliveryWebhookSecretView(DeliveryWebhookConfigView Config, string Secret);
