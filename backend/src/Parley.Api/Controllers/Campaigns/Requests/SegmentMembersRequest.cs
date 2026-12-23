namespace Parley.Api.Controllers.Campaigns.Requests;

/// <summary>Body of a manual segment membership add or remove request.</summary>
public sealed record SegmentMembersRequest(IReadOnlyList<Guid>? ContactIds);
