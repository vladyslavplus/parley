using Mediator;
using Microsoft.EntityFrameworkCore;
using Parley.Campaigns.Contracts.Audit;
using Parley.Campaigns.Contracts.Errors;
using Parley.Campaigns.Persistence;
using Parley.SharedKernel.Outbox.Audit;
using Parley.SharedKernel.Outbox.Publishing;
using Parley.SharedKernel.Results;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Campaigns.Features.Webhooks.Delete;

public sealed class DeleteDeliveryWebhookCommandHandler(
    CampaignsDbContext dbContext,
    ITenantContext tenantContext,
    ICurrentUser currentUser,
    IModuleOutbox<CampaignsDbContext> outbox,
    TimeProvider timeProvider) : IRequestHandler<DeleteDeliveryWebhookCommand, Result>
{
    public async ValueTask<Result> Handle(DeleteDeliveryWebhookCommand command, CancellationToken cancellationToken)
    {
        var webhook = await dbContext.DeliveryWebhooks.FirstOrDefaultAsync(cancellationToken);
        if (webhook is null)
        {
            return Result.Failure(Error.NotFound(CampaignsErrorCodes.DeliveryWebhookNotFound));
        }

        dbContext.DeliveryWebhooks.Remove(webhook);
        outbox.AddAuditRecorded(
            currentUser.RequireUserId(),
            tenantContext.OrganizationId,
            CampaignsAuditActions.DeliveryWebhookDeleted,
            timeProvider,
            CampaignsAuditTargetTypes.DeliveryWebhook,
            webhook.Id);
        await dbContext.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
