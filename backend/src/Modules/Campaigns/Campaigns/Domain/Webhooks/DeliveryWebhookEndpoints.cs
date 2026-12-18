namespace Parley.Campaigns.Domain.Webhooks;

/// <summary>Route shape of the anonymous inbound email-events webhook.</summary>
public static class DeliveryWebhookEndpoints
{
    /// <summary>Route template of the inbound receiver.</summary>
    public const string IngestTemplate = "webhooks/email-events/{organizationId:guid}";

    private const string IngestPrefix = "webhooks/email-events/";

    /// <summary>The receiver path an organization posts to.</summary>
    public static string IngestPath(Guid organizationId) => $"{IngestPrefix}{organizationId:D}";
}
