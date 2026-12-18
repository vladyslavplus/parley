using Mediator;
using Parley.Campaigns.Features.Webhooks.Shared;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Campaigns.Features.Webhooks.Update;

/// <summary>Enables or disables the organization's delivery webhook.</summary>
/// <param name="Enabled">Whether the receiver accepts signed delivery events.</param>
[RequiresPermission(Permissions.OrgManage)]
public sealed record UpdateDeliveryWebhookCommand(bool Enabled) : IRequest<Result<DeliveryWebhookConfigView>>;
