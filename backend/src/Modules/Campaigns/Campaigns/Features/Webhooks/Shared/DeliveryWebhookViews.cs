using Parley.Campaigns.Domain.Webhooks;
using Parley.Campaigns.Options;

namespace Parley.Campaigns.Features.Webhooks.Shared;

/// <summary>Maps a webhook row and the options to the read views.</summary>
public static class DeliveryWebhookViews
{
    public static DeliveryWebhookConfigView ToConfigView(
        DeliveryWebhook? webhook,
        Guid organizationId,
        CampaignsDeliveryWebhookOptions options) => new(
        webhook is not null,
        webhook?.Enabled ?? false,
        organizationId,
        DeliveryWebhookEndpoints.IngestPath(organizationId),
        webhook?.SecretPrefix,
        webhook?.SecretRotatedAt,
        webhook?.LastReceivedAt,
        DeliveryWebhookHeaders.TimestampHeader,
        DeliveryWebhookHeaders.SignatureHeader,
        (int)options.ReplayWindow.TotalSeconds);
}
