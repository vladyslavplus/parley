namespace Parley.Api.Controllers.Campaigns.Requests;

/// <summary>Body of a manual suppression: the email address to suppress.</summary>
public sealed record CreateSuppressionRequest(string? Email);
