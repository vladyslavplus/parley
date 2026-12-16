using Parley.Crm.Domain.Webhooks;
using Parley.Crm.Options;

namespace Parley.Crm.Features.Webhooks.Shared;

/// <summary>Maps a webhook row and the options to the read views.</summary>
public static class OrderWebhookViews
{
    public static OrderWebhookConfigView ToConfigView(OrderWebhook? webhook, Guid organizationId, CrmOrderWebhookOptions options) => new(
        webhook is not null,
        webhook?.Enabled ?? false,
        organizationId,
        OrderWebhookEndpoints.IngestPath(organizationId),
        webhook?.SecretPrefix,
        webhook?.SecretRotatedAt,
        webhook?.LastReceivedAt,
        OrderWebhookHeaders.TimestampHeader,
        OrderWebhookHeaders.SignatureHeader,
        (int)options.ReplayWindow.TotalSeconds);
}
