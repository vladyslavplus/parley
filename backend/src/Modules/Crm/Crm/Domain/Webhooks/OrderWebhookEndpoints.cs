namespace Parley.Crm.Domain.Webhooks;

/// <summary>Route shape of the anonymous inbound order webhook.</summary>
public static class OrderWebhookEndpoints
{
    /// <summary>Route template of the inbound receiver.</summary>
    public const string IngestTemplate = "webhooks/orders/{organizationId:guid}";

    private const string IngestPrefix = "webhooks/orders/";

    /// <summary>The receiver path an organization posts to.</summary>
    public static string IngestPath(Guid organizationId) => $"{IngestPrefix}{organizationId:D}";
}
