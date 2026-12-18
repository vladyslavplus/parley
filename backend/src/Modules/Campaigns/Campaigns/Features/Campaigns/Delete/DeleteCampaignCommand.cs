using Mediator;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Campaigns.Features.Campaigns.Delete;

/// <summary>Hard-deletes a draft campaign whose audience was never frozen.</summary>
/// <param name="Id">Campaign to delete.</param>
[RequiresPermission(Permissions.CampaignsManage)]
public sealed record DeleteCampaignCommand(Guid Id) : IRequest<Result>;
