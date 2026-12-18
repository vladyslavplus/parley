namespace Parley.Api.Controllers.Campaigns.Requests;

/// <summary>Body of a campaign copy request.</summary>
/// <param name="Name">Name of the copy; omit or leave blank to use the localized copy name of the source campaign.</param>
public sealed record CopyCampaignRequest(string? Name);
