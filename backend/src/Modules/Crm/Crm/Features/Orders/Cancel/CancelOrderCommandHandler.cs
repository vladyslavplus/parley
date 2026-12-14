using Mediator;
using Microsoft.EntityFrameworkCore;
using Parley.Crm.Authorization.Scope;
using Parley.Crm.Contracts.Errors;
using Parley.Crm.Contracts.Events;
using Parley.Crm.Domain.Activities;
using Parley.Crm.Domain.Orders;
using Parley.Crm.Features.Contacts.Shared;
using Parley.Crm.Features.Orders.Shared;
using Parley.Crm.Persistence;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Outbox.Publishing;
using Parley.SharedKernel.Persistence.Concurrency;
using Parley.SharedKernel.Results;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Crm.Features.Orders.Cancel;

public sealed class CancelOrderCommandHandler(
    CrmDbContext dbContext,
    ITenantContext tenantContext,
    ICurrentUser currentUser,
    IDataScope dataScope,
    IModuleOutbox<CrmDbContext> outbox,
    TimeProvider timeProvider) : IRequestHandler<CancelOrderCommand, Result<OrderView>>
{
    public async ValueTask<Result<OrderView>> Handle(CancelOrderCommand command, CancellationToken cancellationToken)
    {
        var organizationId = tenantContext.OrganizationId;
        var actorId = currentUser.RequireUserId();
        var scope = await dataScope.ForPermissionAsync(Permissions.OrdersWrite, cancellationToken);
        var visibleContacts = ContactScopeFilter.Apply(dbContext.Contacts.AsNoTracking(), scope);

        var original = await dbContext.Orders.AsNoTracking()
            .Where(order => order.Id == command.OrderId && visibleContacts.Any(contact => contact.Id == order.ContactId))
            .FirstOrDefaultAsync(cancellationToken);
        if (original is null)
        {
            return Result<OrderView>.Failure(Error.NotFound(CrmErrorCodes.OrderNotFound));
        }

        if (original.IsCancellation)
        {
            return Result<OrderView>.Failure(Error.Conflict(CrmErrorCodes.OrderNotCancellable));
        }

        if (await dbContext.Orders.AnyAsync(order => order.CancelledOrderId == original.Id, cancellationToken))
        {
            return Result<OrderView>.Failure(Error.Conflict(CrmErrorCodes.OrderAlreadyCancelled));
        }

        var contact = await ContactLookup.FindTrackedAsync(dbContext, original.ContactId, scope, cancellationToken);
        if (contact is null)
        {
            return Result<OrderView>.Failure(Error.NotFound(CrmErrorCodes.OrderNotFound));
        }

        var now = timeProvider.GetUtcNow();
        var cancellation = new Order
        {
            OrganizationId = organizationId,
            ContactId = original.ContactId,
            ExternalRef = OrderExternalRefs.ForCancellation(original.Id),
            OrderedAt = now.UtcDateTime,
            TotalAmount = -original.TotalAmount,
            Currency = original.Currency,
            LineCount = original.LineCount,
            IsCancellation = true,
            Source = OrderSources.Manual,
            CancelledOrderId = original.Id,
        };

        contact.LastOrderAt = await OrderLastOrderAt.ReadAsync(dbContext, contact.Id, original.Id, cancellationToken);
        dbContext.Entry(contact).Property(c => c.LastOrderAt).IsModified = true;

        dbContext.Orders.Add(cancellation);
        dbContext.Activities.Add(new Activity
        {
            OrganizationId = organizationId,
            Type = ActivityTypes.OrderRecorded,
            ContactId = contact.Id,
            CompanyId = contact.CompanyId,
            ActorUserId = actorId,
            Payload = OrderActivityPayload.For(original.ExternalRef, cancellation.TotalAmount, cancellation.Currency, true),
            OccurredAt = now.UtcDateTime,
        });
        outbox.Add(new OrderRecorded
        {
            OrderId = cancellation.Id,
            ContactId = contact.Id,
            OrderedAt = OrderViews.AsUtc(cancellation.OrderedAt),
            TotalAmount = cancellation.TotalAmount,
            Currency = cancellation.Currency,
            IsCancellation = true,
            CancelledOrderId = original.Id,
            Source = cancellation.Source,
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
        catch (DbUpdateException exception) when (UniqueConstraintViolations.IsViolationOf(exception, CrmSchemaNames.OrderCancelledIndex))
        {
            // A parallel cancel of the same order won the unique index.
            return Result<OrderView>.Failure(Error.Conflict(CrmErrorCodes.OrderAlreadyCancelled));
        }

        return Result<OrderView>.Success(OrderViews.ToView(cancellation, contact, isCancelled: false));
    }
}
