using Mediator;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Campaigns.Features.Campaigns.Results;

/// <summary>Reads the cumulative daily series and score deciles of a campaign result.</summary>
/// <param name="CampaignId">Campaign to read.</param>
[RequiresPermission(Permissions.CampaignsRead)]
public sealed record GetCampaignResultChartsQuery(Guid CampaignId) : IRequest<Result<CampaignResultChartsView>>;
