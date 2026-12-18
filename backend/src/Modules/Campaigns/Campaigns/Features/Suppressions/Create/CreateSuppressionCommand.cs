using Mediator;
using Parley.Campaigns.Features.Suppressions.Shared;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Campaigns.Features.Suppressions.Create;

/// <summary>Adds a manual suppression for an email address of the current organization.</summary>
/// <param name="Email">Email address to suppress; blank or malformed values answer the invalid-email code.</param>
[RequiresPermission(Permissions.CampaignsManage)]
public sealed record CreateSuppressionCommand(string? Email) : IRequest<Result<SuppressionView>>;
