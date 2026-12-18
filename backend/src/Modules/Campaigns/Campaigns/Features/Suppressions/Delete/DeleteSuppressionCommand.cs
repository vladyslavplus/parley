using Mediator;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Campaigns.Features.Suppressions.Delete;

/// <summary>Removes one suppression of the current organization.</summary>
/// <param name="Id">Identifier of the suppression to remove.</param>
[RequiresPermission(Permissions.CampaignsManage)]
public sealed record DeleteSuppressionCommand(Guid Id) : IRequest<Result>;
