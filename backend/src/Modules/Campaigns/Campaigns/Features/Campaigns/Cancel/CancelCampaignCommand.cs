using Mediator;
using Parley.Campaigns.Features.Campaigns.Shared;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Campaigns.Features.Campaigns.Cancel;

/// <summary>
/// Cancels a draft or ready campaign. A sending campaign cannot be cancelled, because its experiment evidence is already
/// being collected. Cancelling a scheduled campaign clears its planned send.
/// </summary>
/// <param name="Id">Campaign to cancel.</param>
[RequiresPermission(Permissions.CampaignsManage)]
public sealed record CancelCampaignCommand(Guid Id) : IRequest<Result<CampaignView>>;
