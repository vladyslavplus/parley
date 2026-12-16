using Mediator;
using Microsoft.AspNetCore.Mvc;
using Parley.Api.Controllers.Common;
using Parley.Api.Controllers.Crm.Requests;
using Parley.Api.Localization;
using Parley.Crm.Features.Webhooks.Delete;
using Parley.Crm.Features.Webhooks.Get;
using Parley.Crm.Features.Webhooks.Rotate;
using Parley.Crm.Features.Webhooks.Shared;
using Parley.Crm.Features.Webhooks.Update;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Errors;
using Parley.SharedKernel.Results;

namespace Parley.Api.Controllers.Crm;

/// <summary>
/// Administration of the signed inbound order webhook. The raw signing secret is returned only by rotate; every read and
/// update shows its prefix instead.
/// </summary>
public sealed class OrderWebhookSettingsController(IMediator mediator, ErrorTextLocalizer errorTexts) : ApiControllerBase(errorTexts)
{
    [HttpGet(CrmRoutes.OrderWebhook)]
    [RequiresPermission(Permissions.OrgManage)]
    [ProducesResponseType<OrderWebhookConfigView>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new GetOrderWebhookConfigQuery(), cancellationToken);
        return FromResult(result, Ok);
    }

    [HttpPost(CrmRoutes.OrderWebhookRotate)]
    [RequiresPermission(Permissions.OrgManage)]
    [ProducesResponseType<OrderWebhookSecretView>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Rotate(CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new RotateOrderWebhookSecretCommand(), cancellationToken);
        return FromResult(result, Ok);
    }

    [HttpPut(CrmRoutes.OrderWebhook)]
    [RequiresPermission(Permissions.OrgManage)]
    [ProducesResponseType<OrderWebhookConfigView>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Update([FromBody] UpdateOrderWebhookRequest? request, CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return Problem(Error.Validation(ErrorCodes.ValidationFailed));
        }

        var result = await mediator.Send(new UpdateOrderWebhookCommand(request.Enabled), cancellationToken);
        return FromResult(result, Ok);
    }

    [HttpDelete(CrmRoutes.OrderWebhook)]
    [RequiresPermission(Permissions.OrgManage)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new DeleteOrderWebhookCommand(), cancellationToken);
        return FromResult(result);
    }
}
