using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Parley.Campaigns.Contracts.Audit;
using Parley.Campaigns.Contracts.Errors;
using Parley.Campaigns.Features.Webhooks.Shared;
using Parley.Campaigns.Options;
using Parley.Campaigns.Persistence;
using Parley.SharedKernel.Outbox.Audit;
using Parley.SharedKernel.Outbox.Publishing;
using Parley.SharedKernel.Results;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Campaigns.Features.Webhooks.Update;

public sealed class UpdateDeliveryWebhookCommandHandler(
    CampaignsDbContext dbContext,
    ITenantContext tenantContext,
    ICurrentUser currentUser,
    IOptions<CampaignsDeliveryWebhookOptions> options,
    IModuleOutbox<CampaignsDbContext> outbox,
    TimeProvider timeProvider) : IRequestHandler<UpdateDeliveryWebhookCommand, Result<DeliveryWebhookConfigView>>
{
    public async ValueTask<Result<DeliveryWebhookConfigView>> Handle(
        UpdateDeliveryWebhookCommand command,
        CancellationToken cancellationToken)
    {
        var organizationId = tenantContext.OrganizationId;
        var webhook = await dbContext.DeliveryWebhooks.FirstOrDefaultAsync(cancellationToken);
        if (webhook is null)
        {
            return Result<DeliveryWebhookConfigView>.Failure(Error.NotFound(CampaignsErrorCodes.DeliveryWebhookNotFound));
        }

        var actorId = currentUser.RequireUserId();
        webhook.Enabled = command.Enabled;
        outbox.AddAuditRecorded(
            actorId,
            organizationId,
            CampaignsAuditActions.DeliveryWebhookUpdated,
            timeProvider,
            CampaignsAuditTargetTypes.DeliveryWebhook,
            webhook.Id);
        await dbContext.SaveChangesAsync(cancellationToken);
        return Result<DeliveryWebhookConfigView>.Success(DeliveryWebhookViews.ToConfigView(webhook, organizationId, options.Value));
    }
}
