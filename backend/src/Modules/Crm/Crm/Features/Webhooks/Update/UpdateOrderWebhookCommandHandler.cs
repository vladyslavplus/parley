using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Parley.Crm.Contracts.Audit;
using Parley.Crm.Contracts.Errors;
using Parley.Crm.Features.Webhooks.Shared;
using Parley.Crm.Options;
using Parley.Crm.Persistence;
using Parley.SharedKernel.Outbox.Audit;
using Parley.SharedKernel.Outbox.Publishing;
using Parley.SharedKernel.Results;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Crm.Features.Webhooks.Update;

public sealed class UpdateOrderWebhookCommandHandler(
    CrmDbContext dbContext,
    ITenantContext tenantContext,
    ICurrentUser currentUser,
    IOptions<CrmOrderWebhookOptions> options,
    IModuleOutbox<CrmDbContext> outbox,
    TimeProvider timeProvider) : IRequestHandler<UpdateOrderWebhookCommand, Result<OrderWebhookConfigView>>
{
    public async ValueTask<Result<OrderWebhookConfigView>> Handle(UpdateOrderWebhookCommand command, CancellationToken cancellationToken)
    {
        var organizationId = tenantContext.OrganizationId;
        var webhook = await dbContext.OrderWebhooks.FirstOrDefaultAsync(cancellationToken);
        if (webhook is null)
        {
            return Result<OrderWebhookConfigView>.Failure(Error.NotFound(CrmErrorCodes.OrderWebhookNotConfigured));
        }

        var actorId = currentUser.RequireUserId();
        webhook.Enabled = command.Enabled;
        webhook.UpdatedByUserId = actorId;
        outbox.AddAuditRecorded(actorId, organizationId, CrmAuditActions.OrderWebhookUpdated, timeProvider, CrmAuditTargetTypes.OrderWebhook, webhook.Id);
        await dbContext.SaveChangesAsync(cancellationToken);
        return Result<OrderWebhookConfigView>.Success(OrderWebhookViews.ToConfigView(webhook, organizationId, options.Value));
    }
}
