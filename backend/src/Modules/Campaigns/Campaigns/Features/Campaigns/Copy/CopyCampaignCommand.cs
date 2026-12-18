using Mediator;
using Parley.Campaigns.Features.Campaigns.Shared;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Campaigns.Features.Campaigns.Copy;

/// <summary>
/// Creates a new draft campaign from any campaign, copying its template, segment and experiment settings. The copied
/// campaign starts fresh: no frozen audience, no schedule, no send history and no pause or completion instants.
/// </summary>
/// <param name="Id">Source campaign to copy.</param>
/// <param name="Name">Name of the copy; null or whitespace uses the localized copy format of the source name.</param>
[RequiresPermission(Permissions.CampaignsManage)]
public sealed record CopyCampaignCommand(Guid Id, string? Name) : IRequest<Result<CampaignView>>;
