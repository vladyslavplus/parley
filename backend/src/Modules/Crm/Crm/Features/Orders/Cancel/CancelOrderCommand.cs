using Mediator;
using Parley.Crm.Features.Orders.Shared;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Crm.Features.Orders.Cancel;

/// <summary>
/// Cancels an order by adding a cancellation row: the negated total, the same currency, contact and line count, and a link to
/// the cancelled order. An order is cancelled at most once; a cancellation cannot be cancelled. A change of an order is a
/// cancellation followed by a new record. Returns the cancellation row.
/// </summary>
/// <param name="OrderId">Order to cancel; out of the caller's scope is reported as not found.</param>
[RequiresPermission(Permissions.OrdersWrite)]
public sealed record CancelOrderCommand(Guid OrderId) : IRequest<Result<OrderView>>;
