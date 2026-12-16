using Mediator;
using Microsoft.EntityFrameworkCore;
using Parley.Crm.Contracts.Audit;
using Parley.Crm.Contracts.Errors;
using Parley.Crm.Persistence;
using Parley.SharedKernel.Outbox.Audit;
using Parley.SharedKernel.Outbox.Publishing;
using Parley.SharedKernel.Results;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Crm.Features.Webhooks.Delete;

public sealed class DeleteOrderWebhookCommandHandler(
    CrmDbContext dbContext,
    ITenantContext tenantContext,
    ICurrentUser currentUser,
    IModuleOutbox<CrmDbContext> outbox,
    TimeProvider timeProvider) : IRequestHandler<DeleteOrderWebhookCommand, Result>
{
    public async ValueTask<Result> Handle(DeleteOrderWebhookCommand command, CancellationToken cancellationToken)
    {
        var webhook = await dbContext.OrderWebhooks.FirstOrDefaultAsync(cancellationToken);
        if (webhook is null)
        {
            return Result.Failure(Error.NotFound(CrmErrorCodes.OrderWebhookNotConfigured));
        }

        dbContext.OrderWebhooks.Remove(webhook);
        outbox.AddAuditRecorded(
            currentUser.RequireUserId(),
            tenantContext.OrganizationId,
            CrmAuditActions.OrderWebhookDeleted,
            timeProvider,
            CrmAuditTargetTypes.OrderWebhook,
            webhook.Id);
        await dbContext.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
