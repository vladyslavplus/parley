namespace Parley.Api.Controllers.Crm.Requests;

/// <summary>Body of a bulk tag attach or detach request for contacts.</summary>
public sealed record BulkContactTagsRequest(IReadOnlyList<Guid>? ContactIds, IReadOnlyList<Guid>? TagIds);
