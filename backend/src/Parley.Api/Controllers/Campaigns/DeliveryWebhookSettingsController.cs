using Mediator;
using Microsoft.AspNetCore.Mvc;
using Parley.Api.Controllers.Campaigns.Requests;
using Parley.Api.Controllers.Common;
using Parley.Api.Localization;
using Parley.Campaigns.Features.Webhooks.Delete;
using Parley.Campaigns.Features.Webhooks.Get;
using Parley.Campaigns.Features.Webhooks.Rotate;
using Parley.Campaigns.Features.Webhooks.Shared;
using Parley.Campaigns.Features.Webhooks.Update;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Errors;
using Parley.SharedKernel.Results;

namespace Parley.Api.Controllers.Campaigns;

/// <summary>
/// Administration of the signed inbound email-events webhook. The raw signing secret is returned only by rotate; every
/// read and update shows its prefix instead.
/// </summary>
public sealed class DeliveryWebhookSettingsController(IMediator mediator, ErrorTextLocalizer errorTexts) : ApiControllerBase(errorTexts)
{
    [HttpGet(CampaignsRoutes.DeliveryWebhook)]
    [RequiresPermission(Permissions.OrgManage)]
    [ProducesResponseType<DeliveryWebhookConfigView>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new GetDeliveryWebhookConfigQuery(), cancellationToken);
        return FromResult(result, Ok);
    }

    [HttpPost(CampaignsRoutes.DeliveryWebhookRotate)]
    [RequiresPermission(Permissions.OrgManage)]
    [ProducesResponseType<DeliveryWebhookSecretView>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Rotate(CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new RotateDeliveryWebhookSecretCommand(), cancellationToken);
        return FromResult(result, Ok);
    }

    [HttpPut(CampaignsRoutes.DeliveryWebhook)]
    [RequiresPermission(Permissions.OrgManage)]
    [ProducesResponseType<DeliveryWebhookConfigView>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Update([FromBody] UpdateDeliveryWebhookRequest? request, CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return Problem(Error.Validation(ErrorCodes.ValidationFailed));
        }

        var result = await mediator.Send(new UpdateDeliveryWebhookCommand(request.Enabled), cancellationToken);
        return FromResult(result, Ok);
    }

    [HttpDelete(CampaignsRoutes.DeliveryWebhook)]
    [RequiresPermission(Permissions.OrgManage)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new DeleteDeliveryWebhookCommand(), cancellationToken);
        return FromResult(result);
    }
}
