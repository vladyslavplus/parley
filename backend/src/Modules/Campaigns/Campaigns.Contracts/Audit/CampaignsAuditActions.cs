namespace Parley.Campaigns.Contracts.Audit;

/// <summary>Action codes of campaigns audit events. Rows carry the code and the record identifier only.</summary>
public static class CampaignsAuditActions
{
    public const string CampaignStarted = "campaigns.campaign.started";

    public const string CampaignCancelled = "campaigns.campaign.cancelled";

    public const string CampaignPaused = "campaigns.campaign.paused";

    public const string CampaignResumed = "campaigns.campaign.resumed";

    public const string CampaignScheduled = "campaigns.campaign.scheduled";

    public const string CampaignDeleted = "campaigns.campaign.deleted";

    public const string CampaignCopied = "campaigns.campaign.copied";

    public const string SuppressionAdded = "campaigns.suppression.added";

    public const string SuppressionRemoved = "campaigns.suppression.removed";

    public const string DeliveryWebhookSecretRotated = "campaigns.delivery_webhook.secret_rotated";

    public const string DeliveryWebhookUpdated = "campaigns.delivery_webhook.updated";

    public const string DeliveryWebhookDeleted = "campaigns.delivery_webhook.deleted";
}
