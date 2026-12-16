namespace Parley.Crm.Features.Webhooks.Shared;

/// <summary>The webhook configuration and the raw signing secret, returned only when a secret is issued or rotated.</summary>
public sealed record OrderWebhookSecretView(OrderWebhookConfigView Config, string SigningSecret);
