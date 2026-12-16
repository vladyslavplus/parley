using Mediator;
using Parley.Crm.Features.Webhooks.Shared;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Crm.Features.Webhooks.Rotate;

/// <summary>
/// Creates the order webhook with a fresh signing secret when none exists, or rotates the secret of the existing row.
/// The raw secret is returned once.
/// </summary>
[RequiresPermission(Permissions.OrgManage)]
public sealed record RotateOrderWebhookSecretCommand : IRequest<Result<OrderWebhookSecretView>>;
