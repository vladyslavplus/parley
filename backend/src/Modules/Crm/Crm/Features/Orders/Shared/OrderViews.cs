using System.Linq.Expressions;
using Parley.Crm.Domain.Contacts;
using Parley.Crm.Domain.Orders;
using Parley.Crm.Shared;

namespace Parley.Crm.Features.Orders.Shared;

/// <summary>Projection and mapping of orders for the read and write endpoints.</summary>
public static class OrderViews
{
    /// <summary>
    /// Row projection. The contact name comes from <paramref name="visibleContacts"/>, so a contact the caller may not see
    /// reveals no name. Each name part is a correlated lookup on the contact key: one statement, no extra round trip.
    /// </summary>
    public static Expression<Func<Order, OrderRow>> RowProjectionFor(IQueryable<Contact> visibleContacts) => order => new OrderRow
    {
        Id = order.Id,
        ContactId = order.ContactId,
        ContactFirstName = visibleContacts.Where(contact => contact.Id == order.ContactId).Select(contact => contact.FirstName).FirstOrDefault(),
        ContactLastName = visibleContacts.Where(contact => contact.Id == order.ContactId).Select(contact => contact.LastName).FirstOrDefault(),
        ContactEmail = visibleContacts.Where(contact => contact.Id == order.ContactId).Select(contact => contact.Email).FirstOrDefault(),
        ExternalRef = order.ExternalRef,
        OrderedAt = order.OrderedAt,
        TotalAmount = order.TotalAmount,
        Currency = order.Currency,
        LineCount = order.LineCount,
        IsCancellation = order.IsCancellation,
        Source = order.Source,
        CancelledOrderId = order.CancelledOrderId,
        IsCancelled = order.Cancellation != null,
    };

    public static OrderView ToView(OrderRow row) => new(
        row.Id,
        row.ContactId,
        ContactDisplayName.Of(row.ContactFirstName, row.ContactLastName, row.ContactEmail),
        row.ExternalRef,
        AsUtc(row.OrderedAt),
        row.TotalAmount,
        row.Currency,
        row.LineCount,
        row.IsCancellation,
        row.Source,
        row.CancelledOrderId,
        row.IsCancelled);

    /// <summary>The view of an order the write endpoints just stored. <paramref name="isCancelled"/> is the answer the caller knows.</summary>
    public static OrderView ToView(Order order, Contact contact, bool isCancelled) => new(
        order.Id,
        order.ContactId,
        ContactDisplayName.Of(contact.FirstName, contact.LastName, contact.Email),
        order.ExternalRef,
        AsUtc(order.OrderedAt),
        order.TotalAmount,
        order.Currency,
        order.LineCount,
        order.IsCancellation,
        order.Source,
        order.CancelledOrderId,
        isCancelled);

    public static DateTimeOffset AsUtc(DateTime instant) =>
        new(DateTime.SpecifyKind(instant, DateTimeKind.Utc));
}
