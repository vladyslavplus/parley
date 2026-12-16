using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using Parley.Crm.Contracts.Audit;
using Parley.Crm.Domain.Webhooks;
using Parley.Crm.Features.Webhooks.Shared;
using Parley.Crm.Options;
using Parley.Crm.Persistence;
using Parley.SharedKernel.Outbox.Audit;
using Parley.SharedKernel.Outbox.Publishing;
using Parley.SharedKernel.Results;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Crm.Features.Webhooks.Rotate;

public sealed class RotateOrderWebhookSecretCommandHandler(
    CrmDbContext dbContext,
    ITenantContext tenantContext,
    ICurrentUser currentUser,
    IOptions<CrmOrderWebhookOptions> options,
    IModuleOutbox<CrmDbContext> outbox,
    TimeProvider timeProvider) : IRequestHandler<RotateOrderWebhookSecretCommand, Result<OrderWebhookSecretView>>
{
    public async ValueTask<Result<OrderWebhookSecretView>> Handle(RotateOrderWebhookSecretCommand command, CancellationToken cancellationToken)
    {
        var organizationId = tenantContext.OrganizationId;
        var actorId = currentUser.RequireUserId();
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var secret = OrderWebhookSecrets.Generate();

        var webhook = await dbContext.OrderWebhooks.FirstOrDefaultAsync(cancellationToken);
        if (webhook is null)
        {
            webhook = new OrderWebhook
            {
                OrganizationId = organizationId,
                Enabled = true,
            };
            dbContext.OrderWebhooks.Add(webhook);
        }

        ApplySecret(webhook, secret, actorId, now);
        outbox.AddAuditRecorded(actorId, organizationId, CrmAuditActions.OrderWebhookSecretRotated, timeProvider, CrmAuditTargetTypes.OrderWebhook, webhook.Id);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two first issues raced for the single row of the organization: the loser rotates the winner's row instead.
            dbContext.ChangeTracker.Clear();
            webhook = await dbContext.OrderWebhooks.FirstAsync(cancellationToken);
            ApplySecret(webhook, secret, actorId, now);
            outbox.AddAuditRecorded(actorId, organizationId, CrmAuditActions.OrderWebhookSecretRotated, timeProvider, CrmAuditTargetTypes.OrderWebhook, webhook.Id);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        var view = new OrderWebhookSecretView(OrderWebhookViews.ToConfigView(webhook, organizationId, options.Value), secret);
        return Result<OrderWebhookSecretView>.Success(view);
    }

    private static void ApplySecret(OrderWebhook webhook, string secret, Guid actorId, DateTime now)
    {
        webhook.SigningSecret = secret;
        webhook.SecretPrefix = OrderWebhookSecrets.PrefixOf(secret);
        webhook.SecretRotatedAt = now;
        webhook.UpdatedByUserId = actorId;
    }
}
