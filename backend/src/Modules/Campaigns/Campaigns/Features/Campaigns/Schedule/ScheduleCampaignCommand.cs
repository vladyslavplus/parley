using Mediator;
using Parley.Campaigns.Features.Campaigns.Shared;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Campaigns.Features.Campaigns.Schedule;

/// <summary>
/// Sets or clears the planned send instant of a ready campaign. A null instant clears the schedule; a planned send must be
/// in the future and within the configured lead time.
/// </summary>
/// <param name="Id">Campaign to schedule.</param>
/// <param name="ScheduledAt">Planned send instant, or null to clear the schedule.</param>
[RequiresPermission(Permissions.CampaignsSend)]
public sealed record ScheduleCampaignCommand(Guid Id, DateTimeOffset? ScheduledAt) : IRequest<Result<CampaignView>>;
