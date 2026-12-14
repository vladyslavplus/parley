using Mediator;
using Parley.Crm.Features.Orders.Shared;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Crm.Features.Orders.Record;

/// <summary>
/// Records an order of a contact by hand. The currency is the organization currency, the source is <c>manual</c>. Without an
/// external reference the order gets a generated one. Writes an <c>order_recorded</c> timeline entry, refreshes the contact's
/// last order instant and publishes <c>OrderRecorded</c>, all in one transaction.
/// </summary>
/// <param name="ContactId">Contact the order belongs to; must be live and inside the caller's <c>orders.write</c> scope.</param>
/// <param name="OrderedAt">Invoice instant, UTC offset allowed.</param>
/// <param name="TotalAmount">Net total, above zero, at most two decimals.</param>
/// <param name="LineCount">Lines of the invoice.</param>
/// <param name="ExternalRef">Invoice number, optional; unique among manual orders of the organization.</param>
[RequiresPermission(Permissions.OrdersWrite)]
public sealed record RecordOrderCommand(
    Guid? ContactId,
    DateTimeOffset? OrderedAt,
    decimal? TotalAmount,
    int? LineCount,
    string? ExternalRef) : IRequest<Result<OrderView>>;
