namespace Parley.Api.Controllers.Campaigns;

/// <summary>Route templates of the campaigns endpoints.</summary>
public static class CampaignsRoutes
{
    public const string Templates = "templates";

    public const string TemplateById = "templates/{id:guid}";

    public const string TemplatePreview = "templates/{id:guid}/preview";

    public const string Segments = "segments";

    public const string SegmentById = "segments/{id:guid}";

    public const string SegmentPreview = "segments/preview";

    public const string SegmentMembers = "segments/{id:guid}/members";

    public const string SegmentMembersRemove = "segments/{id:guid}/members/remove";

    public const string Campaigns = "campaigns";

    public const string CampaignById = "campaigns/{id:guid}";

    public const string CampaignPrepare = "campaigns/{id:guid}/prepare";

    public const string CampaignReview = "campaigns/{id:guid}/review";

    public const string CampaignStart = "campaigns/{id:guid}/start";

    public const string CampaignCancel = "campaigns/{id:guid}/cancel";

    public const string CampaignPause = "campaigns/{id:guid}/pause";

    public const string CampaignResume = "campaigns/{id:guid}/resume";

    public const string CampaignCopy = "campaigns/{id:guid}/copy";

    public const string CampaignSchedule = "campaigns/{id:guid}/schedule";

    public const string CampaignProgress = "campaigns/{id:guid}/progress";

    public const string CampaignTestSend = "campaigns/{id:guid}/test-send";

    public const string CampaignResults = "campaigns/{id:guid}/results";

    public const string CampaignResultsCharts = "campaigns/{id:guid}/results/charts";

    public const string CampaignResultsRefresh = "campaigns/{id:guid}/results/refresh";

    public const string CampaignRecipients = "campaigns/{id:guid}/recipients";

    public const string DeliveryWebhook = "campaigns/delivery-webhook";

    public const string DeliveryWebhookRotate = "campaigns/delivery-webhook/rotate";

    public const string Suppressions = "suppressions";

    public const string SuppressionById = "suppressions/{id:guid}";
}
