using Mediator;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Campaigns.Features.Webhooks.Delete;

/// <summary>Removes the organization's delivery webhook configuration.</summary>
[RequiresPermission(Permissions.OrgManage)]
public sealed record DeleteDeliveryWebhookCommand : IRequest<Result>;
