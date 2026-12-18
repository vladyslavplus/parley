using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Parley.Campaigns.Contracts.Audit;
using Parley.Campaigns.Domain.Webhooks;
using Parley.Campaigns.Features.Webhooks.Shared;
using Parley.Campaigns.Options;
using Parley.Campaigns.Persistence;
using Parley.SharedKernel.Outbox.Audit;
using Parley.SharedKernel.Outbox.Publishing;
using Parley.SharedKernel.Persistence.Concurrency;
using Parley.SharedKernel.Results;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Campaigns.Features.Webhooks.Rotate;

public sealed class RotateDeliveryWebhookSecretCommandHandler(
    CampaignsDbContext dbContext,
    ITenantContext tenantContext,
    ICurrentUser currentUser,
    IOptions<CampaignsDeliveryWebhookOptions> options,
    IModuleOutbox<CampaignsDbContext> outbox,
    TimeProvider timeProvider) : IRequestHandler<RotateDeliveryWebhookSecretCommand, Result<DeliveryWebhookSecretView>>
{
    public async ValueTask<Result<DeliveryWebhookSecretView>> Handle(
        RotateDeliveryWebhookSecretCommand command,
        CancellationToken cancellationToken)
    {
        var organizationId = tenantContext.OrganizationId;
        var actorId = currentUser.RequireUserId();
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var secret = DeliveryWebhookSecret.Generate();

        var webhook = await dbContext.DeliveryWebhooks.FirstOrDefaultAsync(cancellationToken);
        if (webhook is null)
        {
            webhook = new DeliveryWebhook
            {
                OrganizationId = organizationId,
                Enabled = true,
            };
            dbContext.DeliveryWebhooks.Add(webhook);
        }

        ApplySecret(webhook, secret, now);
        outbox.AddAuditRecorded(
            actorId,
            organizationId,
            CampaignsAuditActions.DeliveryWebhookSecretRotated,
            timeProvider,
            CampaignsAuditTargetTypes.DeliveryWebhook,
            webhook.Id);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (UniqueConstraintViolations.IsViolationOf(exception, CampaignsSchemaNames.DeliveryWebhookOrganizationIndex))
        {
            // Two first issues raced for the single row of the organization: the loser rotates the winner's row instead.
            dbContext.ChangeTracker.Clear();
            webhook = await dbContext.DeliveryWebhooks.FirstAsync(cancellationToken);
            ApplySecret(webhook, secret, now);
            outbox.AddAuditRecorded(
                actorId,
                organizationId,
                CampaignsAuditActions.DeliveryWebhookSecretRotated,
                timeProvider,
                CampaignsAuditTargetTypes.DeliveryWebhook,
                webhook.Id);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        var view = new DeliveryWebhookSecretView(DeliveryWebhookViews.ToConfigView(webhook, organizationId, options.Value), secret);
        return Result<DeliveryWebhookSecretView>.Success(view);
    }

    private static void ApplySecret(DeliveryWebhook webhook, string secret, DateTime now)
    {
        webhook.SigningSecret = secret;
        webhook.SecretPrefix = DeliveryWebhookSecret.PrefixOf(secret);
        webhook.SecretRotatedAt = now;
    }
}
