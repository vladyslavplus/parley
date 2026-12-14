using Mediator;
using Microsoft.EntityFrameworkCore;
using Parley.Crm.Contracts.Errors;
using Parley.Crm.Contracts.Events;
using Parley.Crm.Domain.Activities;
using Parley.Crm.Domain.Orders;
using Parley.Crm.Features.Contacts.Shared;
using Parley.Crm.Features.Orders.Shared;
using Parley.Crm.Persistence;
using Parley.Crm.Shared;
using Parley.Crm.Shared.Text;
using Parley.Identity.Contracts.Authorization;
using Parley.Identity.Contracts.Organizations;
using Parley.SharedKernel.Outbox.Publishing;
using Parley.SharedKernel.Persistence.Concurrency;
using Parley.SharedKernel.Results;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Crm.Features.Orders.Record;

public sealed class RecordOrderCommandHandler(
    CrmDbContext dbContext,
    ITenantContext tenantContext,
    ICurrentUser currentUser,
    IDataScope dataScope,
    IOrganizationCurrencyReader organizationCurrency,
    IModuleOutbox<CrmDbContext> outbox,
    TimeProvider timeProvider) : IRequestHandler<RecordOrderCommand, Result<OrderView>>
{
    public async ValueTask<Result<OrderView>> Handle(RecordOrderCommand command, CancellationToken cancellationToken)
    {
        var organizationId = tenantContext.OrganizationId;
        var actorId = currentUser.RequireUserId();
        var scope = await dataScope.ForPermissionAsync(Permissions.OrdersWrite, cancellationToken);

        // A contact outside the caller's scope is reported as missing, the same as one that does not exist.
        var contact = await ContactLookup.FindTrackedAsync(dbContext, command.ContactId.GetValueOrDefault(), scope, cancellationToken);
        if (contact is null)
        {
            return Result<OrderView>.Failure(CrmErrors.Field(nameof(RecordOrderCommand.ContactId), CrmErrorCodes.OrderContactNotFound));
        }

        var currency = await organizationCurrency.ReadAsync(cancellationToken);
        if (currency is null)
        {
            return Result<OrderView>.Failure(Error.Failure(CrmErrorCodes.OrderCurrencyUnknown));
        }

        var externalRef = TextValues.Optional(command.ExternalRef);
        if (externalRef is not null
            && await dbContext.Orders.AnyAsync(
                order => order.Source == OrderSources.Manual && order.ExternalRef == externalRef,
                cancellationToken))
        {
            return Result<OrderView>.Failure(Error.Conflict(CrmErrorCodes.OrderExternalRefTaken));
        }

        var now = timeProvider.GetUtcNow();
        var order = new Order
        {
            OrganizationId = organizationId,
            ContactId = contact.Id,
            OrderedAt = command.OrderedAt.GetValueOrDefault().UtcDateTime,
            TotalAmount = command.TotalAmount.GetValueOrDefault(),
            Currency = currency,
            LineCount = command.LineCount.GetValueOrDefault(),
            IsCancellation = false,
            Source = OrderSources.Manual,
        };
        order.ExternalRef = externalRef ?? OrderExternalRefs.ForManual(order.Id);

        contact.LastOrderAt = OrderLastOrderAt.Including(
            await OrderLastOrderAt.ReadAsync(dbContext, contact.Id, null, cancellationToken),
            order.OrderedAt);
        dbContext.Entry(contact).Property(c => c.LastOrderAt).IsModified = true;

        dbContext.Orders.Add(order);
        dbContext.Activities.Add(new Activity
        {
            OrganizationId = organizationId,
            Type = ActivityTypes.OrderRecorded,
            ContactId = contact.Id,
            CompanyId = contact.CompanyId,
            ActorUserId = actorId,
            Payload = OrderActivityPayload.For(order.ExternalRef, order.TotalAmount, order.Currency, order.IsCancellation),
            OccurredAt = order.OrderedAt,
        });
        outbox.Add(new OrderRecorded
        {
            OrderId = order.Id,
            ContactId = contact.Id,
            OrderedAt = OrderViews.AsUtc(order.OrderedAt),
            TotalAmount = order.TotalAmount,
            Currency = order.Currency,
            IsCancellation = false,
            CancelledOrderId = null,
            Source = order.Source,
            OccurredAt = now,
        });

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // A parallel record or cancel of the same contact moved its last order first.
            return Result<OrderView>.Failure(ConcurrencyErrors.ToConflictError());
        }
        catch (DbUpdateException exception) when (UniqueConstraintViolations.IsViolationOf(exception, CrmSchemaNames.OrderSourceIndex))
        {
            // A parallel record of the same invoice number won the unique index.
            return Result<OrderView>.Failure(Error.Conflict(CrmErrorCodes.OrderExternalRefTaken));
        }

        return Result<OrderView>.Success(OrderViews.ToView(order, contact, isCancelled: false));
    }
}
