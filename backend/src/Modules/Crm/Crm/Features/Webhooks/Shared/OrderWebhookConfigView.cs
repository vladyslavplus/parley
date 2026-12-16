namespace Parley.Crm.Features.Webhooks.Shared;

/// <summary>
/// Configuration of the organization's order webhook. Never carries the signing secret: only its prefix, the signing
/// headers, the receiver path and the replay window are shown.
/// </summary>
public sealed record OrderWebhookConfigView(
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
