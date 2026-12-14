using System.Net.Http.Json;
using Parley.Api.Controllers.Crm;

namespace Parley.IntegrationTests.Crm.Support;

/// <summary>Requests for the order endpoints: record by hand and cancel. Each call sends its own idempotency key unless one is given.</summary>
public static class OrderApi
{
    private const string IdempotencyKeyHeader = Parley.Api.ApiConstants.IdempotencyKeyHeader;

    public static Task<HttpResponseMessage> RecordAsync(
        HttpClient client,
        Guid contactId,
        DateTimeOffset orderedAt,
        decimal totalAmount,
        CancellationToken cancellationToken,
        string? idempotencyKey = null) =>
        PostAsync(
            client,
            CrmRoutes.Orders,
            new { contactId, orderedAt, totalAmount, lineCount = 1 },
            idempotencyKey ?? Guid.NewGuid().ToString("N"),
            cancellationToken);

    public static Task<HttpResponseMessage> CancelAsync(HttpClient client, Guid orderId, CancellationToken cancellationToken) =>
        PostAsync(
            client,
            Parley.IntegrationTests.Identity.Support.IdentityApi.Route(CrmRoutes.OrderCancel, orderId),
            new { },
            Guid.NewGuid().ToString("N"),
            cancellationToken);

    private static async Task<HttpResponseMessage> PostAsync(
        HttpClient client,
        string route,
        object body,
        string idempotencyKey,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, route) { Content = JsonContent.Create(body) };
        request.Headers.Add(IdempotencyKeyHeader, idempotencyKey);
        return await client.SendAsync(request, cancellationToken);
    }
}
