namespace Parley.Campaigns.Features.Webhooks.Shared;

/// <summary>The delivery webhook configuration of the current organization, with the raw secret never included.</summary>
public sealed record DeliveryWebhookConfigView(
    bool Configured,
    bool Enabled,
    Guid OrganizationId,
    string EndpointPath,
    string? SecretPrefix,
    DateTime? SecretRotatedAt,
    DateTime? LastReceivedAt,
    string TimestampHeader,
    string SignatureHeader,
    int ReplayWindowSeconds);
