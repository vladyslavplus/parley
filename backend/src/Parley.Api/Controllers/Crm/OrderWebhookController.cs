using Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Parley.Api.Controllers.Common;
using Parley.Api.Localization;
using Parley.Api.RateLimiting;
using Parley.Crm.Domain.Webhooks;
using Parley.Crm.Features.Webhooks.Receive;
using Parley.Crm.Features.Webhooks.Shared;
using Parley.Crm.Shared;
using Parley.SharedKernel.Authorization;

namespace Parley.Api.Controllers.Crm;

/// <summary>
/// Anonymous receiver of signed inbound orders. The raw request body is read up to the configured size limit and passed with
/// the timestamp and signature headers to the handler, which authenticates it against the organization's signing secret
/// before any write. Bodies above the limit answer 413, and the route has its own rate limit.
/// </summary>
public sealed class OrderWebhookController(IMediator mediator, ErrorTextLocalizer errorTexts) : ApiControllerBase(errorTexts)
{
    [HttpPost(CrmRoutes.OrderWebhookIngest)]
    [PermissionOptOut(PermissionOptOutKind.Anonymous)]
    [EnableRateLimiting(CrmRateLimitPolicies.OrderWebhook)]
    [RequestSizeLimit(CrmLimits.OrderWebhookMaximumBodyBytes)]
    [ProducesResponseType<OrderWebhookReceiptView>(StatusCodes.Status201Created)]
    [ProducesResponseType<OrderWebhookReceiptView>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status413PayloadTooLarge)]
    public async Task<IActionResult> Receive([FromRoute] Guid organizationId, CancellationToken cancellationToken)
    {
        var rawBody = await ReadBodyAsync(cancellationToken);
        if (rawBody is null)
        {
            return StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        var timestampHeader = Request.Headers[OrderWebhookHeaders.TimestampHeader].ToString();
        var signatureHeader = Request.Headers[OrderWebhookHeaders.SignatureHeader].ToString();
        var result = await mediator.Send(
            new ReceiveOrderWebhookCommand(organizationId, timestampHeader, signatureHeader, rawBody),
            cancellationToken);
        return FromResult(result, MapReceipt);
    }

    private async Task<byte[]?> ReadBodyAsync(CancellationToken cancellationToken)
    {
        if (Request.ContentLength is > CrmLimits.OrderWebhookMaximumBodyBytes)
        {
            return null;
        }

        try
        {
            using var buffer = new MemoryStream();
            var chunk = new byte[8192];
            while (true)
            {
                var read = await Request.Body.ReadAsync(chunk, cancellationToken);
                if (read == 0)
                {
                    return buffer.ToArray();
                }

                if (buffer.Length + read > CrmLimits.OrderWebhookMaximumBodyBytes)
                {
                    return null;
                }

                buffer.Write(chunk, 0, read);
            }
        }
        catch (BadHttpRequestException exception) when (exception.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return null;
        }
    }

    private IActionResult MapReceipt(OrderWebhookReceiptView receipt) =>
        receipt.Duplicate
            ? Ok(receipt)
            : Created($"{CrmRoutes.Orders}/{receipt.OrderId:D}", receipt);
}
