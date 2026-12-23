using Mediator;
using Microsoft.AspNetCore.Mvc;
using Parley.Api.Controllers.Common;
using Parley.Api.Controllers.Crm.Requests;
using Parley.Api.Localization;
using Parley.Crm.Features.SavedViews.Create;
using Parley.Crm.Features.SavedViews.Delete;
using Parley.Crm.Features.SavedViews.List;
using Parley.Crm.Features.SavedViews.Shared;
using Parley.Crm.Features.SavedViews.Update;
using Parley.SharedKernel.Authorization;

namespace Parley.Api.Controllers.Crm;

/// <summary>Saved table views: list for one table, create, replace and delete private or organization-shared views.</summary>
public sealed class SavedViewsController(IMediator mediator, ErrorTextLocalizer errorTexts) : ApiControllerBase(errorTexts)
{
    [HttpGet(CrmRoutes.SavedViews)]
    [PermissionOptOut(PermissionOptOutKind.AuthenticatedOnly)]
    [ProducesResponseType<IReadOnlyList<SavedTableViewDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> List([FromQuery] string? table, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new ListSavedViewsQuery(table ?? string.Empty), cancellationToken);
        return FromResult(result, Ok);
    }

    [HttpPost(CrmRoutes.SavedViews)]
    [PermissionOptOut(PermissionOptOutKind.AuthenticatedOnly)]
    [ProducesResponseType<SavedTableViewDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create([FromBody] CreateSavedViewRequest? request, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(
            new CreateSavedViewCommand(
                request?.TableKey ?? string.Empty,
                request?.Name ?? string.Empty,
                request?.IsShared ?? false,
                request?.State),
            cancellationToken);
        return FromResult(result, view => Created($"{CrmRoutes.SavedViews}/{view.Id:D}", view));
    }

    [HttpPut(CrmRoutes.SavedViewById)]
    [PermissionOptOut(PermissionOptOutKind.AuthenticatedOnly)]
    [ProducesResponseType<SavedTableViewDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Update(
        Guid id,
        [FromBody] UpdateSavedViewRequest? request,
        CancellationToken cancellationToken)
    {
        var result = await mediator.Send(
            new UpdateSavedViewCommand(
                id,
                request?.Name ?? string.Empty,
                request?.IsShared ?? false,
                request?.State,
                request?.Version ?? 0u),
            cancellationToken);
        return FromResult(result, Ok);
    }

    [HttpDelete(CrmRoutes.SavedViewById)]
    [PermissionOptOut(PermissionOptOutKind.AuthenticatedOnly)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new DeleteSavedViewCommand(id), cancellationToken);
        return FromResult(result);
    }
}
