using Mediator;
using Parley.Crm.Features.Orders.Shared;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Crm.Features.Orders.Summary;

/// <summary>
/// Totals of the orders the caller may see under the same filters as the order list. Counts orders and cancellation rows
/// apart, sums the net revenue (cancellations are negative) and counts the distinct customers with an order in the filter.
/// </summary>
/// <param name="Filter">The filters shared with the order list.</param>
[RequiresPermission(Permissions.OrdersRead)]
public sealed record GetOrdersSummaryQuery(OrderFilter Filter) : IRequest<Result<OrdersSummaryView>>;
