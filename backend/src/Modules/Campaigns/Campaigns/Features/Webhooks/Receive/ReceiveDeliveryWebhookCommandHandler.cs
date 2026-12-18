using System.Text.Json;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Parley.Campaigns.Contracts.Audit;
using Parley.Campaigns.Contracts.Errors;
using Parley.Campaigns.Domain.Suppressions;
using Parley.Campaigns.Domain.Webhooks;
using Parley.Campaigns.Features.Webhooks.Shared;
using Parley.Campaigns.Options;
using Parley.Campaigns.Persistence;
using Parley.Campaigns.Shared;
using Parley.Crm.Contracts.Recipients;
using Parley.SharedKernel.Outbox.Audit;
using Parley.SharedKernel.Outbox.Publishing;
using Parley.SharedKernel.Persistence.Concurrency;
using Parley.SharedKernel.Results;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Campaigns.Features.Webhooks.Receive;

/// <summary>
/// Verifies and records a delivery event delivered by the signed inbound webhook. Every authentication failure answers
/// the same unauthorized code before any write, so the endpoint reveals nothing about which organizations are configured.
/// A duplicate external event returns the existing outcome without a second suppression; events, suppressions, audit rows
/// and the latest received instant commit together.
/// </summary>
public sealed class ReceiveDeliveryWebhookCommandHandler(
    CampaignsDbContext dbContext,
    IMutableTenantContext tenantContext,
    IOptions<CampaignsDeliveryWebhookOptions> options,
    ICrmContactEmailLookup contactLookup,
    IModuleOutbox<CampaignsDbContext> outbox,
    TimeProvider timeProvider) : IRequestHandler<ReceiveDeliveryWebhookCommand, Result<DeliveryWebhookReceiptView>>
{
    private static readonly JsonSerializerOptions PayloadJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    public async ValueTask<Result<DeliveryWebhookReceiptView>> Handle(
        ReceiveDeliveryWebhookCommand command,
        CancellationToken cancellationToken)
    {
        // No sign-in on this request: the route names the organization, and the scope ends with the request.
        tenantContext.Set(command.OrganizationId);
        try
        {
            return await ReceiveAsync(command, cancellationToken);
        }
        finally
        {
            tenantContext.Clear();
        }
    }

    private async Task<Result<DeliveryWebhookReceiptView>> ReceiveAsync(
        ReceiveDeliveryWebhookCommand command,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var webhook = await dbContext.DeliveryWebhooks.AsNoTracking().FirstOrDefaultAsync(cancellationToken);
        if (webhook is null
            || !webhook.Enabled
            || !DeliveryWebhookSignature.TryParseTimestamp(command.TimestampHeader, now, options.Value.ReplayWindow, out _)
            || !DeliveryWebhookSignature.Matches(webhook.SigningSecret, command.TimestampHeader, command.RawBody, command.SignatureHeader))
        {
            return Result<DeliveryWebhookReceiptView>.Failure(Error.Unauthorized(CampaignsErrorCodes.DeliveryWebhookUnauthorized));
        }

        DeliveryWebhookPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<DeliveryWebhookPayload>(command.RawBody, PayloadJsonOptions);
        }
        catch (JsonException)
        {
            return InvalidPayload();
        }

        if (payload is null)
        {
            return InvalidPayload();
        }

        var eventId = payload.EventId?.Trim();
        if (string.IsNullOrEmpty(eventId) || eventId.Length > CampaignsLimits.DeliveryWebhookEventIdMaximumLength)
        {
            return InvalidPayload();
        }

        var eventType = payload.EventType?.Trim();
        if (eventType is null || !DeliveryWebhookEventTypes.IsKnown(eventType))
        {
            return InvalidPayload();
        }

        if (!SuppressionAddresses.IsValid(payload.Email))
        {
            return InvalidPayload();
        }

        if (payload.OccurredAt is { } occurredAt && occurredAt > now + CampaignsDeliveryWebhookOptions.OccurredAtFutureTolerance)
        {
            return InvalidPayload();
        }

        var emailNormalized = SuppressionAddresses.Normalize(payload.Email)!;
        var existingEvent = await dbContext.DeliveryWebhookEvents
            .AsNoTracking()
            .AnyAsync(row => row.ExternalEventId == eventId, cancellationToken);
        if (existingEvent)
        {
            await StampLastReceivedAsync(webhook.Id, now.UtcDateTime, cancellationToken);
            var existingSuppressionId = await FindSuppressionIdAsync(emailNormalized, cancellationToken);
            return Result<DeliveryWebhookReceiptView>.Success(new DeliveryWebhookReceiptView(existingSuppressionId, true, false));
        }

        var nowUtc = now.UtcDateTime;
        var suppressedAt = payload.OccurredAt?.UtcDateTime ?? nowUtc;
        Guid? resolvedContactId = null;
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var existingSuppression = await dbContext.Suppressions
                .FirstOrDefaultAsync(suppression => suppression.EmailNormalized == emailNormalized, cancellationToken);
            if (existingSuppression is null || existingSuppression.ContactId is null)
            {
                resolvedContactId = await contactLookup.FindContactIdByNormalizedEmailAsync(emailNormalized, cancellationToken);
            }

            Guid suppressionId;
            var created = existingSuppression is null;
            if (existingSuppression is null)
            {
                var suppression = new Suppression
                {
                    OrganizationId = command.OrganizationId,
                    ContactId = resolvedContactId,
                    EmailNormalized = emailNormalized,
                    Reason = eventType,
                    SuppressedAt = suppressedAt,
                };
                dbContext.Suppressions.Add(suppression);
                outbox.AddAuditRecorded(
                    actorUserId: null,
                    command.OrganizationId,
                    CampaignsAuditActions.SuppressionAdded,
                    timeProvider,
                    CampaignsAuditTargetTypes.Suppression,
                    suppression.Id);
                suppressionId = suppression.Id;
            }
            else
            {
                suppressionId = existingSuppression.Id;
                if (existingSuppression.ContactId is null && resolvedContactId is not null)
                {
                    existingSuppression.ContactId = resolvedContactId;
                }
            }

            dbContext.DeliveryWebhookEvents.Add(new DeliveryWebhookEvent
            {
                OrganizationId = command.OrganizationId,
                ExternalEventId = eventId,
                EventType = eventType,
                EmailNormalized = emailNormalized,
                ReceivedAt = nowUtc,
            });
            await StampLastReceivedAsync(webhook.Id, nowUtc, cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Result<DeliveryWebhookReceiptView>.Success(new DeliveryWebhookReceiptView(suppressionId, false, created));
        }
        catch (DbUpdateException exception) when (UniqueConstraintViolations.IsViolationOf(exception, CampaignsSchemaNames.DeliveryWebhookEventExternalIndex))
        {
            return await RecordDuplicateEventAsync(webhook.Id, emailNormalized, nowUtc, transaction, cancellationToken);
        }
        catch (DbUpdateException exception) when (UniqueConstraintViolations.IsViolationOf(exception, CampaignsSchemaNames.SuppressionEmailIndex))
        {
            await transaction.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            return await RecordAgainstExistingSuppressionAsync(
                command.OrganizationId,
                webhook.Id,
                eventId,
                eventType,
                emailNormalized,
                suppressedAt,
                resolvedContactId,
                nowUtc,
                cancellationToken);
        }
    }

    private async Task<Result<DeliveryWebhookReceiptView>> RecordAgainstExistingSuppressionAsync(
        Guid organizationId,
        Guid webhookId,
        string eventId,
        string eventType,
        string emailNormalized,
        DateTime suppressedAt,
        Guid? resolvedContactId,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var existingSuppression = await dbContext.Suppressions
                .FirstOrDefaultAsync(suppression => suppression.EmailNormalized == emailNormalized, cancellationToken);
            if (existingSuppression is not null && existingSuppression.ContactId is null && resolvedContactId is not null)
            {
                existingSuppression.ContactId = resolvedContactId;
            }

            Guid suppressionId;
            var created = false;
            if (existingSuppression is null)
            {
                var suppression = new Suppression
                {
                    OrganizationId = organizationId,
                    ContactId = resolvedContactId,
                    EmailNormalized = emailNormalized,
                    Reason = eventType,
                    SuppressedAt = suppressedAt,
                };
                dbContext.Suppressions.Add(suppression);
                outbox.AddAuditRecorded(
                    actorUserId: null,
                    organizationId,
                    CampaignsAuditActions.SuppressionAdded,
                    timeProvider,
                    CampaignsAuditTargetTypes.Suppression,
                    suppression.Id);
                suppressionId = suppression.Id;
                created = true;
            }
            else
            {
                suppressionId = existingSuppression.Id;
            }

            dbContext.DeliveryWebhookEvents.Add(new DeliveryWebhookEvent
            {
                OrganizationId = organizationId,
                ExternalEventId = eventId,
                EventType = eventType,
                EmailNormalized = emailNormalized,
                ReceivedAt = nowUtc,
            });
            await StampLastReceivedAsync(webhookId, nowUtc, cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Result<DeliveryWebhookReceiptView>.Success(new DeliveryWebhookReceiptView(suppressionId, false, created));
        }
        catch (DbUpdateException exception) when (UniqueConstraintViolations.IsViolationOf(exception, CampaignsSchemaNames.DeliveryWebhookEventExternalIndex))
        {
            await transaction.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            await StampLastReceivedAsync(webhookId, nowUtc, cancellationToken);
            var suppressionId = await FindSuppressionIdAsync(emailNormalized, cancellationToken);
            return Result<DeliveryWebhookReceiptView>.Success(new DeliveryWebhookReceiptView(suppressionId, true, false));
        }
    }

    private async Task<Result<DeliveryWebhookReceiptView>> RecordDuplicateEventAsync(
        Guid webhookId,
        string emailNormalized,
        DateTime nowUtc,
        Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction,
        CancellationToken cancellationToken)
    {
        await transaction.RollbackAsync(cancellationToken);
        dbContext.ChangeTracker.Clear();
        await StampLastReceivedAsync(webhookId, nowUtc, cancellationToken);
        var suppressionId = await FindSuppressionIdAsync(emailNormalized, cancellationToken);
        return Result<DeliveryWebhookReceiptView>.Success(new DeliveryWebhookReceiptView(suppressionId, true, false));
    }

    private Task StampLastReceivedAsync(Guid webhookId, DateTime receivedAt, CancellationToken cancellationToken) =>
        dbContext.DeliveryWebhooks
            .Where(row => row.Id == webhookId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(row => row.LastReceivedAt, receivedAt)
                .SetProperty(row => row.UpdatedAt, receivedAt), cancellationToken);

    private Task<Guid?> FindSuppressionIdAsync(string emailNormalized, CancellationToken cancellationToken) =>
        dbContext.Suppressions
            .AsNoTracking()
            .Where(suppression => suppression.EmailNormalized == emailNormalized)
            .Select(suppression => (Guid?)suppression.Id)
            .FirstOrDefaultAsync(cancellationToken);

    private static Result<DeliveryWebhookReceiptView> InvalidPayload() =>
        Result<DeliveryWebhookReceiptView>.Failure(Error.Validation(CampaignsErrorCodes.DeliveryWebhookPayloadInvalid));
}
