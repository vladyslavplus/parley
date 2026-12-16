using Mediator;
using Microsoft.AspNetCore.Mvc;
using Parley.Api.Controllers.Common;
using Parley.Api.Controllers.Crm.Requests;
using Parley.Api.Idempotency;
using Parley.Api.Localization;
using Parley.Crm.Features.Orders.Cancel;
using Parley.Crm.Features.Orders.Get;
using Parley.Crm.Features.Orders.List;
using Parley.Crm.Features.Orders.Record;
using Parley.Crm.Features.Orders.Shared;
using Parley.Crm.Features.Orders.Summary;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Paging;

namespace Parley.Api.Controllers.Crm;

/// <summary>Order history of the contacts: list, read, summary, record by hand and cancel.</summary>
public sealed class OrdersController(IMediator mediator, ErrorTextLocalizer errorTexts) : ApiControllerBase(errorTexts)
{
    /// <summary>Lists the orders the caller may see, newest first by default.</summary>
    /// <param name="after">Opaque cursor of the page after the one before.</param>
    /// <param name="limit">Page size.</param>
    /// <param name="q">Free-text search over the order's invoice number.</param>
    /// <param name="contactId">Only orders of this contact.</param>
    /// <param name="companyId">Only orders of contacts of this company.</param>
    /// <param name="orderedFrom">Earliest order instant, inclusive, ISO 8601 with an offset. Clients convert a calendar day in their own time zone to an instant.</param>
    /// <param name="orderedTo">Order instant the range ends before, exclusive, ISO 8601 with an offset. Must not be earlier than <c>orderedFrom</c>.</param>
    /// <param name="source">Only orders of this source: <c>manual</c>, <c>demo_seed</c>, <c>demo_simulated</c>, <c>csv_import</c> or <c>webhook</c>.</param>
    /// <param name="cancellations">Cancellation rows: <c>include</c> (default), <c>exclude</c> or <c>only</c>.</param>
    /// <param name="sort">Sort field.</param>
    /// <param name="order">Sort direction, <c>asc</c> or <c>desc</c>.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    [HttpGet(CrmRoutes.Orders)]
    [RequiresPermission(Permissions.OrdersRead)]
    [ProducesResponseType<KeysetCursorPage<OrderView>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> List(
        [FromQuery] string? after,
        [FromQuery] int? limit,
        [FromQuery] string? q,
        [FromQuery] Guid? contactId,
        [FromQuery] Guid? companyId,
        [FromQuery] DateTimeOffset? orderedFrom,
        [FromQuery] DateTimeOffset? orderedTo,
        [FromQuery] string? source,
        [FromQuery] string? cancellations,
        [FromQuery] string? sort,
        [FromQuery] string? order,
        CancellationToken cancellationToken)
    {
        var filter = new OrderFilter(q, contactId, companyId, orderedFrom, orderedTo, source, cancellations);
        var result = await mediator.Send(new ListOrdersQuery(after, limit, filter, sort, order), cancellationToken);
        return FromResult(result, Ok);
    }

    /// <summary>Totals of the orders under the same filters as the list.</summary>
    /// <param name="q">Free-text search over the invoice number.</param>
    /// <param name="contactId">Only orders of this contact.</param>
    /// <param name="companyId">Only orders of contacts of this company.</param>
    /// <param name="orderedFrom">Earliest order instant, inclusive.</param>
    /// <param name="orderedTo">Order instant the range ends before, exclusive.</param>
    /// <param name="source">Only orders of this source.</param>
    /// <param name="cancellations">Cancellation rows: <c>include</c> (default), <c>exclude</c> or <c>only</c>.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    [HttpGet(CrmRoutes.OrdersSummary)]
    [RequiresPermission(Permissions.OrdersRead)]
    [ProducesResponseType<OrdersSummaryView>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Summary(
        [FromQuery] string? q,
        [FromQuery] Guid? contactId,
        [FromQuery] Guid? companyId,
        [FromQuery] DateTimeOffset? orderedFrom,
        [FromQuery] DateTimeOffset? orderedTo,
        [FromQuery] string? source,
        [FromQuery] string? cancellations,
        CancellationToken cancellationToken)
    {
        var filter = new OrderFilter(q, contactId, companyId, orderedFrom, orderedTo, source, cancellations);
        var result = await mediator.Send(new GetOrdersSummaryQuery(filter), cancellationToken);
        return FromResult(result, Ok);
    }

    [HttpGet(CrmRoutes.OrderById)]
    [RequiresPermission(Permissions.OrdersRead)]
    [ProducesResponseType<OrderView>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new GetOrderQuery(id), cancellationToken);
        return FromResult(result, Ok);
    }

    /// <summary>Records an order of a contact by hand. The currency is the organization currency.</summary>
    /// <param name="request">Contact, instant, net total, line count and an optional invoice number.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    [HttpPost(CrmRoutes.Orders)]
    [CrmIdempotencyKey]
    [RequiresPermission(Permissions.OrdersWrite)]
    [ProducesResponseType<OrderView>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Record([FromBody] RecordOrderRequest? request, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(
            new RecordOrderCommand(
                request?.ContactId,
                request?.OrderedAt,
                request?.TotalAmount,
                request?.LineCount,
                request?.ExternalRef),
            cancellationToken);
        return FromResult(result, view => Created($"{CrmRoutes.Orders}/{view.Id:D}", view));
    }

    /// <summary>Cancels an order by adding its cancellation row. An order is cancelled at most once.</summary>
    /// <param name="id">Order to cancel.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    [HttpPost(CrmRoutes.OrderCancel)]
    [CrmIdempotencyKey]
    [RequiresPermission(Permissions.OrdersWrite)]
    [ProducesResponseType<OrderView>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new CancelOrderCommand(id), cancellationToken);
        return FromResult(result, view => Created($"{CrmRoutes.Orders}/{view.Id:D}", view));
    }
}
