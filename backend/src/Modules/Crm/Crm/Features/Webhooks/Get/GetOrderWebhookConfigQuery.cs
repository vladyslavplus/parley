using Mediator;
using Parley.Crm.Features.Webhooks.Shared;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Crm.Features.Webhooks.Get;

/// <summary>Reads the order webhook configuration of the current organization. The raw secret is never returned.</summary>
[RequiresPermission(Permissions.OrgManage)]
public sealed record GetOrderWebhookConfigQuery : IRequest<Result<OrderWebhookConfigView>>;
