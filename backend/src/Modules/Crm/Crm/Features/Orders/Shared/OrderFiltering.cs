using Microsoft.EntityFrameworkCore;
using Parley.Crm.Domain.Contacts;
using Parley.Crm.Domain.Orders;
using Parley.SharedKernel.Search;

namespace Parley.Crm.Features.Orders.Shared;

/// <summary>The one place that turns an <see cref="OrderFilter"/> into a query. The list and the summary both use it.</summary>
public static class OrderFiltering
{
    /// <summary>Keeps the orders whose contact is visible and that match the filter.</summary>
    public static IQueryable<Order> Apply(IQueryable<Order> orders, IQueryable<Contact> visibleContacts, OrderFilter filter)
    {
        if (filter.ContactId is { } contactId)
        {
            visibleContacts = visibleContacts.Where(contact => contact.Id == contactId);
        }

        if (filter.CompanyId is { } companyId)
        {
            visibleContacts = visibleContacts.Where(contact => contact.CompanyId == companyId);
        }

        orders = orders.Where(order => visibleContacts.Any(contact => contact.Id == order.ContactId));

        if (filter.OrderedFrom is { } from)
        {
            var start = from.UtcDateTime;
            orders = orders.Where(order => order.OrderedAt >= start);
        }

        if (filter.OrderedTo is { } to)
        {
            var end = to.UtcDateTime;
            orders = orders.Where(order => order.OrderedAt < end);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = LikePattern.Contains(filter.Search);
            orders = orders.Where(order => EF.Functions.ILike(order.ExternalRef, pattern));
        }

        if (filter.Source is { } source)
        {
            orders = orders.Where(order => order.Source == source);
        }

        return filter.Cancellations switch
        {
            OrderCancellationFilters.Exclude => orders.Where(order => !order.IsCancellation),
            OrderCancellationFilters.Only => orders.Where(order => order.IsCancellation),
            _ => orders,
        };
    }
}
