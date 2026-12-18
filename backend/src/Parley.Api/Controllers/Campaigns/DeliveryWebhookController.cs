using Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Parley.Api.Controllers.Common;
using Parley.Api.Localization;
using Parley.Api.RateLimiting;
using Parley.Campaigns.Domain.Webhooks;
using Parley.Campaigns.Features.Webhooks.Receive;
using Parley.Campaigns.Features.Webhooks.Shared;
using Parley.Campaigns.Shared;
using Parley.SharedKernel.Authorization;

namespace Parley.Api.Controllers.Campaigns;

/// <summary>
/// Anonymous receiver of signed email delivery events. The raw request body is read up to the configured size limit and
/// passed with the timestamp and signature headers to the handler, which authenticates it against the organization's
/// signing secret before any write. Bodies above the limit answer 413, and the route has its own rate limit.
/// </summary>
public sealed class DeliveryWebhookController(IMediator mediator, ErrorTextLocalizer errorTexts) : ApiControllerBase(errorTexts)
{
    [HttpPost(DeliveryWebhookEndpoints.IngestTemplate)]
    [PermissionOptOut(PermissionOptOutKind.Anonymous)]
    [EnableRateLimiting(CampaignsRateLimitPolicies.DeliveryWebhook)]
    [RequestSizeLimit(CampaignsLimits.DeliveryWebhookMaximumBodyBytes)]
    [ProducesResponseType<DeliveryWebhookReceiptView>(StatusCodes.Status201Created)]
    [ProducesResponseType<DeliveryWebhookReceiptView>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status413PayloadTooLarge)]
    public async Task<IActionResult> Receive([FromRoute] Guid organizationId, CancellationToken cancellationToken)
    {
        var rawBody = await ReadBodyAsync(cancellationToken);
        if (rawBody is null)
        {
            return StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        var timestampHeader = Request.Headers[DeliveryWebhookHeaders.TimestampHeader].ToString();
        var signatureHeader = Request.Headers[DeliveryWebhookHeaders.SignatureHeader].ToString();
        var result = await mediator.Send(
            new ReceiveDeliveryWebhookCommand(organizationId, timestampHeader, signatureHeader, rawBody),
            cancellationToken);
        return FromResult(result, MapReceipt);
    }

    private async Task<byte[]?> ReadBodyAsync(CancellationToken cancellationToken)
    {
        if (Request.ContentLength is > CampaignsLimits.DeliveryWebhookMaximumBodyBytes)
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

                if (buffer.Length + read > CampaignsLimits.DeliveryWebhookMaximumBodyBytes)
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

    private IActionResult MapReceipt(DeliveryWebhookReceiptView receipt) =>
        receipt.Created && receipt.SuppressionId is { } suppressionId
            ? Created($"{CampaignsRoutes.Suppressions}/{suppressionId:D}", receipt)
            : Ok(receipt);
}
