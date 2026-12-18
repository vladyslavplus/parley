using Mediator;
using Parley.Campaigns.Features.Webhooks.Shared;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Campaigns.Features.Webhooks.Receive;

/// <summary>
/// An anonymous signed delivery webhook request. The organization in the route selects the tenant; the timestamp and
/// signature headers authenticate the raw body against that organization's signing secret.
/// </summary>
/// <param name="OrganizationId">Organization whose webhook receives the request.</param>
/// <param name="TimestampHeader">Raw value of the timestamp header.</param>
/// <param name="SignatureHeader">Raw value of the signature header.</param>
/// <param name="RawBody">Exact raw request body bytes.</param>
[PermissionOptOut(PermissionOptOutKind.Anonymous)]
public sealed record ReceiveDeliveryWebhookCommand(
    Guid OrganizationId,
    string TimestampHeader,
    string SignatureHeader,
    byte[] RawBody) : IRequest<Result<DeliveryWebhookReceiptView>>;
