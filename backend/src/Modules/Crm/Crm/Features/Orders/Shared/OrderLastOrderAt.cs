using Microsoft.EntityFrameworkCore;
using Parley.Crm.Persistence;

namespace Parley.Crm.Features.Orders.Shared;

/// <summary>
/// The contact's latest order instant that still stands: the latest non-cancellation order that no cancellation row cancels.
/// Feeds <c>Contact.LastOrderAt</c>, which the customer metrics and the RFM segments read.
/// </summary>
public static class OrderLastOrderAt
{
    /// <summary>Reads the value after the write, leaving out <paramref name="excludedOrderId"/> when it is about to be cancelled.</summary>
    public static Task<DateTime?> ReadAsync(CrmDbContext dbContext, Guid contactId, Guid? excludedOrderId, CancellationToken cancellationToken) =>
        dbContext.Orders.AsNoTracking()
            .Where(order => order.ContactId == contactId
                && !order.IsCancellation
                && order.Cancellation == null
                && (excludedOrderId == null || order.Id != excludedOrderId))
            .MaxAsync(order => (DateTime?)order.OrderedAt, cancellationToken);

    /// <summary>The later of the current value and an order instant that is about to be stored.</summary>
    public static DateTime Including(DateTime? current, DateTime orderedAt) =>
        current is { } value && value >= orderedAt ? value : orderedAt;
}
