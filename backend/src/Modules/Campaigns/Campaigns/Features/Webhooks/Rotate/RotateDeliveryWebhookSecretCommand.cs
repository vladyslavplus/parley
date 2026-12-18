using Mediator;
using Parley.Campaigns.Features.Webhooks.Shared;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Campaigns.Features.Webhooks.Rotate;

/// <summary>
/// Creates the delivery webhook with a fresh signing secret when none exists, or rotates the secret of the existing row.
/// The raw secret is returned once.
/// </summary>
[RequiresPermission(Permissions.OrgManage)]
public sealed record RotateDeliveryWebhookSecretCommand : IRequest<Result<DeliveryWebhookSecretView>>;
