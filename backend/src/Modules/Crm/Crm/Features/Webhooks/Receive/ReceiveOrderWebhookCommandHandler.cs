using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Parley.Crm.Contracts.Errors;
using Parley.Crm.Contracts.Events;
using Parley.Crm.Domain.Activities;
using Parley.Crm.Domain.Contacts;
using Parley.Crm.Domain.Orders;
using Parley.Crm.Domain.Webhooks;
using Parley.Crm.Features.Orders.Shared;
using Parley.Crm.Features.Webhooks.Shared;
using Parley.Crm.Options;
using Parley.Crm.Persistence;
using Parley.Crm.Shared;
using Parley.Crm.Shared.Text;
using Parley.Identity.Contracts.Organizations;
using Parley.SharedKernel.Outbox.Publishing;
using Parley.SharedKernel.Persistence.Concurrency;
using Parley.SharedKernel.Results;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Crm.Features.Webhooks.Receive;

/// <summary>
/// Verifies and records an order delivered by the signed inbound webhook. Every authentication failure answers the same
/// unauthorized code before any write, so the endpoint reveals nothing about which organizations are configured. The order,
/// its activity, the contact's last order instant and the outbox event commit together; a replay of the same external
/// reference returns the existing order without a second write.
/// </summary>
public sealed class ReceiveOrderWebhookCommandHandler(
    CrmDbContext dbContext,
    IMutableTenantContext tenantContext,
    IOptions<CrmOrderWebhookOptions> webhookOptions,
    IOptions<CrmOrderOptions> orderOptions,
    IOrganizationCurrencyReader organizationCurrency,
    IModuleOutbox<CrmDbContext> outbox,
    TimeProvider timeProvider) : IRequestHandler<ReceiveOrderWebhookCommand, Result<OrderWebhookReceiptView>>
{
    private static readonly JsonSerializerOptions PayloadJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    public async ValueTask<Result<OrderWebhookReceiptView>> Handle(ReceiveOrderWebhookCommand command, CancellationToken cancellationToken)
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

    private async Task<Result<OrderWebhookReceiptView>> ReceiveAsync(ReceiveOrderWebhookCommand command, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var webhook = await dbContext.OrderWebhooks.AsNoTracking().FirstOrDefaultAsync(cancellationToken);
        if (webhook is null
            || !webhook.Enabled
            || !OrderWebhookSignature.TryParseTimestamp(command.TimestampHeader, now, webhookOptions.Value.ReplayWindow, out _)
            || !OrderWebhookSignature.Matches(webhook.SigningSecret, command.TimestampHeader, command.RawBody, command.SignatureHeader))
        {
            return Result<OrderWebhookReceiptView>.Failure(Error.Unauthorized(CrmErrorCodes.OrderWebhookUnauthorized));
        }

        OrderWebhookPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<OrderWebhookPayload>(command.RawBody, PayloadJsonOptions);
        }
        catch (JsonException)
        {
            return Result<OrderWebhookReceiptView>.Failure(Error.Validation(CrmErrorCodes.OrderWebhookPayloadInvalid));
        }

        if (!TryValidate(payload, now, orderOptions.Value.FutureTolerance, out var parsed))
        {
            return Result<OrderWebhookReceiptView>.Failure(Error.Validation(CrmErrorCodes.OrderWebhookPayloadInvalid));
        }

        if (parsed.ContactExternalRef is null && parsed.ContactEmail is null)
        {
            return Result<OrderWebhookReceiptView>.Failure(Error.Validation(CrmErrorCodes.OrderWebhookContactRequired));
        }

        var existing = await dbContext.Orders
            .AsNoTracking()
            .Where(order => order.Source == OrderSources.Webhook && order.ExternalRef == parsed.ExternalRef)
            .Select(order => new { order.Id })
            .FirstOrDefaultAsync(cancellationToken);
        if (existing is not null)
        {
            await StampLastReceivedAsync(webhook.Id, now.UtcDateTime, cancellationToken);
            return Result<OrderWebhookReceiptView>.Success(new OrderWebhookReceiptView(existing.Id, true));
        }

        var contactResolution = await ResolveContactAsync(parsed, cancellationToken);
        if (contactResolution.Error is not null)
        {
            return Result<OrderWebhookReceiptView>.Failure(contactResolution.Error);
        }

        var contact = contactResolution.Contact!;
        var currency = await organizationCurrency.ReadAsync(cancellationToken);
        if (currency is null)
        {
            return Result<OrderWebhookReceiptView>.Failure(Error.Failure(CrmErrorCodes.OrderCurrencyUnknown));
        }

        var order = new Order
        {
            OrganizationId = command.OrganizationId,
            ContactId = contact.Id,
            ExternalRef = parsed.ExternalRef,
            OrderedAt = parsed.OrderedAt.UtcDateTime,
            TotalAmount = parsed.TotalAmount,
            Currency = currency,
            LineCount = parsed.LineCount,
            IsCancellation = parsed.IsCancellation,
            Source = OrderSources.Webhook,
            CancelledOrderId = null,
        };

        if (!order.IsCancellation)
        {
            contact.LastOrderAt = OrderLastOrderAt.Including(
                await OrderLastOrderAt.ReadAsync(dbContext, contact.Id, null, cancellationToken),
                order.OrderedAt);
            dbContext.Entry(contact).Property(property => property.LastOrderAt).IsModified = true;
        }

        dbContext.Orders.Add(order);
        dbContext.Activities.Add(new Activity
        {
            OrganizationId = command.OrganizationId,
            Type = ActivityTypes.OrderRecorded,
            ContactId = contact.Id,
            CompanyId = contact.CompanyId,
            ActorUserId = null,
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
            IsCancellation = order.IsCancellation,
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
            return Result<OrderWebhookReceiptView>.Failure(ConcurrencyErrors.ToConflictError());
        }
        catch (DbUpdateException exception) when (UniqueConstraintViolations.IsViolationOf(exception, CrmSchemaNames.OrderSourceIndex))
        {
            // A parallel delivery of the same external reference won the unique index: answer as a replay.
            dbContext.ChangeTracker.Clear();
            var raced = await dbContext.Orders
                .AsNoTracking()
                .Where(row => row.Source == OrderSources.Webhook && row.ExternalRef == parsed.ExternalRef)
                .Select(row => new { row.Id })
                .FirstAsync(cancellationToken);
            await StampLastReceivedAsync(webhook.Id, now.UtcDateTime, cancellationToken);
            return Result<OrderWebhookReceiptView>.Success(new OrderWebhookReceiptView(raced.Id, true));
        }

        await StampLastReceivedAsync(webhook.Id, now.UtcDateTime, cancellationToken);
        return Result<OrderWebhookReceiptView>.Success(new OrderWebhookReceiptView(order.Id, false));
    }

    private Task StampLastReceivedAsync(Guid webhookId, DateTime receivedAt, CancellationToken cancellationToken) =>
        dbContext.OrderWebhooks
            .Where(row => row.Id == webhookId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.LastReceivedAt, receivedAt), cancellationToken);

    private static bool TryValidate(
        OrderWebhookPayload? payload,
        DateTimeOffset now,
        TimeSpan futureTolerance,
        [NotNullWhen(true)] out ParsedOrder? parsed)
    {
        parsed = null;
        if (payload is null)
        {
            return false;
        }

        var externalRef = TextValues.Optional(payload.ExternalRef);
        if (externalRef is null || externalRef.Length > CrmLimits.ExternalRefMaximumLength)
        {
            return false;
        }

        if (payload.OrderedAt is not { } orderedAtText
            || !TryParseOrderedAt(orderedAtText, out var orderedAt)
            || orderedAt > now + futureTolerance)
        {
            return false;
        }

        if (payload.TotalAmount is not { } amount
            || decimal.Round(amount, CrmLimits.MoneyScale) != amount
            || amount < -CrmLimits.OrderTotalMaximum
            || amount > CrmLimits.OrderTotalMaximum)
        {
            return false;
        }

        var isCancellation = payload.IsCancellation ?? false;
        if (isCancellation ? amount >= 0m : amount <= 0m)
        {
            return false;
        }

        var lineCount = payload.LineCount ?? 1;
        if (lineCount is < 1 or > CrmLimits.OrderLineCountMaximum)
        {
            return false;
        }

        var contactExternalRef = TextValues.Optional(payload.ContactExternalRef);
        if (contactExternalRef is { Length: > CrmLimits.ExternalRefMaximumLength })
        {
            return false;
        }

        var contactEmail = TextValues.Optional(payload.ContactEmail);
        if (contactEmail is { Length: > CrmLimits.EmailMaximumLength })
        {
            return false;
        }

        parsed = new ParsedOrder(externalRef, orderedAt, amount, lineCount, isCancellation, contactExternalRef, contactEmail);
        return true;
    }

    private static bool TryParseOrderedAt(string text, out DateTimeOffset orderedAt)
    {
        orderedAt = default;
        if (!HasExplicitOffset(text))
        {
            return false;
        }

        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out orderedAt);
    }

    private static bool HasExplicitOffset(string text)
    {
        if (text.EndsWith('Z') || text.EndsWith('z'))
        {
            return true;
        }

        var timeIndex = text.IndexOfAny(['T', 't']);
        if (timeIndex < 0)
        {
            return false;
        }

        var signIndex = Math.Max(text.LastIndexOf('+'), text.LastIndexOf('-'));
        if (signIndex <= timeIndex || signIndex == text.Length - 1)
        {
            return false;
        }

        return text[(signIndex + 1)..] switch
        {
            [var h1, var h2] => char.IsAsciiDigit(h1) && char.IsAsciiDigit(h2),
            [var h1, var h2, var h3, var h4] => char.IsAsciiDigit(h1) && char.IsAsciiDigit(h2) && char.IsAsciiDigit(h3) && char.IsAsciiDigit(h4),
            [var h1, var h2, ':', var m1, var m2] => char.IsAsciiDigit(h1) && char.IsAsciiDigit(h2) && char.IsAsciiDigit(m1) && char.IsAsciiDigit(m2),
            _ => false,
        };
    }

    private async Task<ContactResolution> ResolveContactAsync(ParsedOrder parsed, CancellationToken cancellationToken)
    {
        if (parsed.ContactExternalRef is not null)
        {
            var matches = await dbContext.Contacts
                .Where(contact => contact.DeletedAt == null && contact.ExternalRef == parsed.ContactExternalRef)
                .ToListAsync(cancellationToken);
            return matches.Count switch
            {
                0 => new ContactResolution(null, Error.NotFound(CrmErrorCodes.OrderWebhookContactNotFound)),
                1 => new ContactResolution(matches[0], null),
                _ => new ContactResolution(null, Error.Conflict(CrmErrorCodes.OrderWebhookContactAmbiguous)),
            };
        }

        var normalized = TextValues.NormalizeEmail(parsed.ContactEmail);
        var contact = normalized is null
            ? null
            : await dbContext.Contacts
                .FirstOrDefaultAsync(row => row.DeletedAt == null && row.EmailNormalized == normalized, cancellationToken);
        return contact is null
            ? new ContactResolution(null, Error.NotFound(CrmErrorCodes.OrderWebhookContactNotFound))
            : new ContactResolution(contact, null);
    }

    private sealed record ParsedOrder(
        string ExternalRef,
        DateTimeOffset OrderedAt,
        decimal TotalAmount,
        int LineCount,
        bool IsCancellation,
        string? ContactExternalRef,
        string? ContactEmail);

    private sealed record ContactResolution(Contact? Contact, Error? Error);
}
