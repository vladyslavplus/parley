using Mediator;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Crm.Features.Webhooks.Delete;

/// <summary>Removes the organization's order webhook configuration.</summary>
[RequiresPermission(Permissions.OrgManage)]
public sealed record DeleteOrderWebhookCommand : IRequest<Result>;
