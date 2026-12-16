using Mediator;
using Parley.Crm.Features.Webhooks.Shared;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Crm.Features.Webhooks.Update;

/// <summary>Enables or disables the organization's order webhook.</summary>
/// <param name="Enabled">Whether the receiver accepts signed orders.</param>
[RequiresPermission(Permissions.OrgManage)]
public sealed record UpdateOrderWebhookCommand(bool Enabled) : IRequest<Result<OrderWebhookConfigView>>;
