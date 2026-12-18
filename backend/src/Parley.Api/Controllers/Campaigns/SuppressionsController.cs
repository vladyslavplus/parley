using Mediator;
using Microsoft.AspNetCore.Mvc;
using Parley.Api.Controllers.Campaigns.Requests;
using Parley.Api.Controllers.Common;
using Parley.Api.Idempotency;
using Parley.Api.Localization;
using Parley.Campaigns.Features.Suppressions.Create;
using Parley.Campaigns.Features.Suppressions.Delete;
using Parley.Campaigns.Features.Suppressions.List;
using Parley.Campaigns.Features.Suppressions.Shared;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Paging;

namespace Parley.Api.Controllers.Campaigns;

/// <summary>Manual suppression management: list, add and remove suppressed email addresses.</summary>
public sealed class SuppressionsController(IMediator mediator, ErrorTextLocalizer errorTexts) : ApiControllerBase(errorTexts)
{
    [HttpGet(CampaignsRoutes.Suppressions)]
    [RequiresPermission(Permissions.CampaignsRead)]
    [ProducesResponseType<KeysetCursorPage<SuppressionView>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> List(
        [FromQuery] string? after,
        [FromQuery] int? limit,
        [FromQuery] string? q,
        [FromQuery] string? reason,
        [FromQuery] string? sort,
        [FromQuery] string? order,
        CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new ListSuppressionsQuery(after, limit, q, reason, sort, order), cancellationToken);
        return FromResult(result, Ok);
    }

    [HttpPost(CampaignsRoutes.Suppressions)]
    [RequiresPermission(Permissions.CampaignsManage)]
    [CampaignsIdempotencyKey]
    [ProducesResponseType<SuppressionView>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create([FromBody] CreateSuppressionRequest? request, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new CreateSuppressionCommand(request?.Email), cancellationToken);
        return FromResult(result, view => Created($"{CampaignsRoutes.Suppressions}/{view.Id:D}", view));
    }

    [HttpDelete(CampaignsRoutes.SuppressionById)]
    [RequiresPermission(Permissions.CampaignsManage)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new DeleteSuppressionCommand(id), cancellationToken);
        return FromResult(result);
    }
}
