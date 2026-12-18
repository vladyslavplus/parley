namespace Parley.Api.Controllers.Campaigns.Requests;

/// <summary>Body of a campaign schedule request.</summary>
/// <param name="ScheduledAt">Planned send instant; omit or null to clear the schedule.</param>
public sealed record ScheduleCampaignRequest(DateTimeOffset? ScheduledAt);
