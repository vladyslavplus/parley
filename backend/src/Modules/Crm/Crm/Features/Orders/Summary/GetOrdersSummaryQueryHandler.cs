using Mediator;
using Microsoft.EntityFrameworkCore;
using Parley.Crm.Authorization.Scope;
using Parley.Crm.Contracts.Errors;
using Parley.Crm.Features.Orders.Shared;
using Parley.Crm.Persistence;
using Parley.Identity.Contracts.Authorization;
using Parley.Identity.Contracts.Organizations;
using Parley.SharedKernel.Results;

namespace Parley.Crm.Features.Orders.Summary;

public sealed class GetOrdersSummaryQueryHandler(
    CrmDbContext dbContext,
    IDataScope dataScope,
    IOrganizationCurrencyReader organizationCurrency) : IRequestHandler<GetOrdersSummaryQuery, Result<OrdersSummaryView>>
{
    public async ValueTask<Result<OrdersSummaryView>> Handle(GetOrdersSummaryQuery query, CancellationToken cancellationToken)
    {
        var currency = await organizationCurrency.ReadAsync(cancellationToken);
        if (currency is null)
        {
            return Result<OrdersSummaryView>.Failure(Error.Failure(CrmErrorCodes.OrderCurrencyUnknown));
        }

        var scope = await dataScope.ForPermissionAsync(Permissions.OrdersRead, cancellationToken);
        var visibleContacts = ContactScopeFilter.Apply(dbContext.Contacts.AsNoTracking(), scope);
        var orders = OrderFiltering.Apply(dbContext.Orders.AsNoTracking(), visibleContacts, query.Filter);

        var orderCount = await orders.CountAsync(order => !order.IsCancellation, cancellationToken);
        var cancellationCount = await orders.CountAsync(order => order.IsCancellation, cancellationToken);
        var netRevenue = await orders.SumAsync(order => order.TotalAmount, cancellationToken);
        var customers = await orders
            .Where(order => !order.IsCancellation)
            .Select(order => order.ContactId)
            .Distinct()
            .CountAsync(cancellationToken);

        return Result<OrdersSummaryView>.Success(new OrdersSummaryView(orderCount, cancellationCount, netRevenue, customers, currency));
    }
}
