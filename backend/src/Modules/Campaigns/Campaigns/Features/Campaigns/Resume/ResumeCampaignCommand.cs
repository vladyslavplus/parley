using Mediator;
using Parley.Campaigns.Features.Campaigns.Shared;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Campaigns.Features.Campaigns.Resume;

/// <summary>
/// Resumes a paused campaign and queues its send job again. The original start instant is kept, so the attribution window
/// is unchanged.
/// </summary>
/// <param name="Id">Campaign to resume.</param>
[RequiresPermission(Permissions.CampaignsSend)]
public sealed record ResumeCampaignCommand(Guid Id) : IRequest<Result<CampaignView>>;
