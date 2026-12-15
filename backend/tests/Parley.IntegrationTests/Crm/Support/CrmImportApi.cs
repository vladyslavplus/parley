using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Parley.Api.Controllers.Crm;
using Parley.Crm.Domain.Imports;
using Parley.IntegrationTests.Identity.Support;
using Parley.IntegrationTests.Infrastructure.Auth;

namespace Parley.IntegrationTests.Crm.Support;

/// <summary>Helpers for the contact and order import endpoints: preview, start, poll, download errors.</summary>
public static class CrmImportApi
{
    private const string IdempotencyKeyHeader = Parley.Api.ApiConstants.IdempotencyKeyHeader;
    private const string StatusProperty = "status";
    private const int MaximumPollAttempts = 200;
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(100);

    public static string ImportRoute(string kind, Guid id) =>
        IdentityApi.Route(kind == CrmImportKinds.Contacts ? CrmRoutes.ContactImportById : CrmRoutes.OrderImportById, id);

    public static string ErrorsRoute(string kind, Guid id) =>
        IdentityApi.Route(kind == CrmImportKinds.Contacts ? CrmRoutes.ContactImportErrors : CrmRoutes.OrderImportErrors, id);

    public static Dictionary<string, object?> Body(
        string csvText,
        Dictionary<string, string> columnMapping,
        string? delimiter = null,
        string? duplicateMode = null)
    {
        var body = new Dictionary<string, object?>
        {
            ["csvText"] = csvText,
            ["columnMapping"] = columnMapping,
        };
        if (delimiter is not null)
        {
            body["delimiter"] = delimiter;
        }

        if (duplicateMode is not null)
        {
            body["duplicateMode"] = duplicateMode;
        }

        return body;
    }

    public static async Task<HttpResponseMessage> PreviewAsync(
        HttpClient client,
        string kind,
        object body,
        CancellationToken cancellationToken)
    {
        var route = kind == CrmImportKinds.Contacts ? CrmRoutes.ContactImportsPreview : CrmRoutes.OrderImportsPreview;
        using var request = new HttpRequestMessage(HttpMethod.Post, route) { Content = JsonContent.Create(body) };
        return await client.SendAsync(request, cancellationToken);
    }

    public static async Task<HttpResponseMessage> StartAsync(
        HttpClient client,
        string kind,
        string? idempotencyKey,
        object body,
        CancellationToken cancellationToken)
    {
        var route = kind == CrmImportKinds.Contacts ? CrmRoutes.ContactImports : CrmRoutes.OrderImports;
        using var request = new HttpRequestMessage(HttpMethod.Post, route) { Content = JsonContent.Create(body) };
        if (idempotencyKey is not null)
        {
            request.Headers.Add(IdempotencyKeyHeader, idempotencyKey);
        }

        return await client.SendAsync(request, cancellationToken);
    }

    public static async Task<Guid> ImportIdOfAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var view = await AuthTestClient.ReadJsonAsync(response, cancellationToken);
        return view.GetProperty("id").GetGuid();
    }

    public static async Task<JsonElement> StatusAsync(
        HttpClient client,
        string kind,
        Guid importId,
        CancellationToken cancellationToken)
    {
        var response = await client.GetAsync(ImportRoute(kind, importId), cancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return await AuthTestClient.ReadJsonAsync(response, cancellationToken);
    }

    public static async Task<JsonElement> WaitForCompletedAsync(
        HttpClient client,
        string kind,
        Guid importId,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < MaximumPollAttempts; attempt++)
        {
            var view = await StatusAsync(client, kind, importId, cancellationToken);
            var status = view.GetProperty(StatusProperty).GetString();
            if (status == CrmImportStatuses.Completed)
            {
                return view;
            }

            status.Should().NotBe(CrmImportStatuses.Failed, $"import {importId} failed");
            await Task.Delay(PollInterval, cancellationToken);
        }

        throw new TimeoutException($"Import {importId} did not complete in time.");
    }

    public static Task<HttpResponseMessage> DownloadErrorsAsync(
        HttpClient client,
        string kind,
        Guid importId,
        CancellationToken cancellationToken) =>
        client.GetAsync(ErrorsRoute(kind, importId), cancellationToken);
}
