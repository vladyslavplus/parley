namespace Parley.Campaigns.Contracts.Audit;

/// <summary>Target types of campaigns audit events.</summary>
public static class CampaignsAuditTargetTypes
{
    public const string Campaign = "campaign";

    public const string Suppression = "suppression";

    public const string DeliveryWebhook = "delivery_webhook";
}
