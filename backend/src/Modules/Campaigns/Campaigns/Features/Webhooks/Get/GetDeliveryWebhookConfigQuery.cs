using Mediator;
using Parley.Campaigns.Features.Webhooks.Shared;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Campaigns.Features.Webhooks.Get;

/// <summary>Reads the delivery webhook configuration of the current organization. The raw secret is never returned.</summary>
[RequiresPermission(Permissions.OrgManage)]
public sealed record GetDeliveryWebhookConfigQuery : IRequest<Result<DeliveryWebhookConfigView>>;
