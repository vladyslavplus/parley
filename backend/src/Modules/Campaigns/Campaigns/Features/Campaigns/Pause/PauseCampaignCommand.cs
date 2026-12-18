using Mediator;
using Parley.Campaigns.Features.Campaigns.Shared;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Campaigns.Features.Campaigns.Pause;

/// <summary>Pauses a sending campaign. No further email is handed to the mail server once the pause commits.</summary>
/// <param name="Id">Campaign to pause.</param>
[RequiresPermission(Permissions.CampaignsSend)]
public sealed record PauseCampaignCommand(Guid Id) : IRequest<Result<CampaignView>>;
