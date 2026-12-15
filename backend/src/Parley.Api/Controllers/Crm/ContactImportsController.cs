using Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Parley.Api.Controllers.Common;
using Parley.Api.Controllers.Crm.Requests;
using Parley.Api.Idempotency;
using Parley.Api.Localization;
using Parley.Crm.Features.Imports.Download;
using Parley.Crm.Features.Imports.Get;
using Parley.Crm.Features.Imports.Preview;
using Parley.Crm.Features.Imports.Shared;
using Parley.Crm.Features.Imports.Start;
using Parley.Crm.Shared;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;

namespace Parley.Api.Controllers.Crm;

/// <summary>Contact CSV imports: preview, start with an idempotency key, poll the status and download the error report.</summary>
[RequestSizeLimit(CrmLimits.ImportRequestMaximumBytes)]
public sealed class ContactImportsController(IMediator mediator, ErrorTextLocalizer errorTexts) : ApiControllerBase(errorTexts)
{
    private const string CsvContentType = "text/csv; charset=utf-8";

    [HttpPost(CrmRoutes.ContactImportsPreview)]
    [RequiresPermission(Permissions.ContactsWrite)]
    [ProducesResponseType<CrmImportPreviewView>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Preview(
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] CrmImportRequest? request,
        CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new PreviewContactImportCommand(Input(request)), cancellationToken);
        return FromResult(result, Ok);
    }

    [HttpPost(CrmRoutes.ContactImports)]
    [CrmIdempotencyKey]
    [RequiresPermission(Permissions.ContactsWrite)]
    [ProducesResponseType<CrmImportView>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Start(
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] CrmImportRequest? request,
        CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new StartContactImportCommand(Input(request)), cancellationToken);
        return FromResult(result, view => Accepted(ImportLocation(view.Id), view));
    }

    [HttpGet(CrmRoutes.ContactImportById)]
    [RequiresPermission(Permissions.ContactsWrite)]
    [ProducesResponseType<CrmImportView>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new GetContactImportQuery(id), cancellationToken);
        return FromResult(result, Ok);
    }

    [HttpGet(CrmRoutes.ContactImportErrors)]
    [RequiresPermission(Permissions.ContactsWrite)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DownloadErrors(Guid id, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new DownloadContactImportQuery(id), cancellationToken);
        return FromResult(result, file => PhysicalFile(file.Path, CsvContentType, file.DownloadName));
    }

    private static CrmImportRequestInput Input(CrmImportRequest? request) =>
        new(request?.CsvText, request?.Delimiter, request?.ColumnMapping, request?.DuplicateMode);

    private static string ImportLocation(Guid id) => $"{CrmRoutes.ContactImports}/{id:D}";
}
