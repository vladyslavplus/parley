using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Parley.Insights.Contracts.Errors;
using Parley.Insights.Options;

namespace Parley.Insights.Features.Scoring.Client;

/// <summary>
/// Typed HTTP client of the per-organization CLV fit endpoint. It carries the shared key and a fresh request id like the
/// scoring client, but it has no automatic retry: a fit is heavy and must not be duplicated by the transport. The client's own
/// timeout comes from the registered refit timeout in <c>Insights:ClvRefit</c>.
/// </summary>
public sealed class ClvRefitServiceClient(HttpClient http, IOptions<InsightsScoringOptions> options)
{
    /// <summary>Header carrying the shared key. The key is a secret and is never logged.</summary>
    private const string KeyHeader = "X-Parley-Ml-Key";

    /// <summary>Header carrying the request id the service echoes in its logs and error bodies.</summary>
    private const string RequestIdHeader = "X-Request-Id";

    private const string FitClvPath = "fit/clv";

    private const string CodeInsufficientData = "ml.clv_fit.insufficient_data";

    private const string CodeConvergenceFailed = "ml.clv_fit.convergence_failed";

    private const string CodeBatchTooLarge = "ml.request.batch_too_large";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Sends the organization's anonymized summaries to <c>POST /fit/clv</c>. A refused call carries a stable insights code:
    /// the service's own detail text is never surfaced. A cancelled caller token propagates as cancellation.
    /// </summary>
    public async Task<ClvFitResponse> FitClvAsync(ClvFitRequest request, CancellationToken cancellationToken)
    {
        var key = options.Value.ApiKey;
        if (string.IsNullOrWhiteSpace(key))
        {
            // Refused before any call: a fit without a key fails with the stable code; no request leaves the host.
            throw new ScoringServiceException(InsightsErrorCodes.ScoringServiceRejected);
        }

        using var message = new HttpRequestMessage(HttpMethod.Post, FitClvPath);
        message.Headers.Add(KeyHeader, key);
        message.Headers.Add(RequestIdHeader, Guid.NewGuid().ToString("D"));
        message.Content = JsonContent.Create(request, options: JsonOptions);

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(message, cancellationToken);
        }
        catch (HttpRequestException)
        {
            throw new ScoringServiceException(InsightsErrorCodes.ScoringServiceUnavailable);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The client timeout of InsightsClvRefitOptions.TimeoutSeconds, not a cancelled fit.
            throw new ScoringServiceException(InsightsErrorCodes.ScoringServiceUnavailable);
        }

        using (response)
        {
            try
            {
                if (!response.IsSuccessStatusCode)
                {
                    throw new ScoringServiceException(await ReadFailureCodeAsync(response, cancellationToken));
                }

                var result = await response.Content.ReadFromJsonAsync<ClvFitResponse>(JsonOptions, cancellationToken);
                return result ?? throw new ScoringServiceException(InsightsErrorCodes.ClvRefitFailed);
            }
            catch (HttpRequestException)
            {
                throw new ScoringServiceException(InsightsErrorCodes.ScoringServiceUnavailable);
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new ScoringServiceException(InsightsErrorCodes.ScoringServiceUnavailable);
            }
            catch (JsonException)
            {
                throw new ScoringServiceException(InsightsErrorCodes.ClvRefitFailed);
            }
            catch (NotSupportedException)
            {
                throw new ScoringServiceException(InsightsErrorCodes.ClvRefitFailed);
            }
        }
    }

    private static async Task<string> ReadFailureCodeAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        string? code = null;
        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("code", out var value)
                && value.ValueKind == JsonValueKind.String)
            {
                code = value.GetString();
            }
        }
        catch (JsonException)
        {
            // A non-JSON error body maps by status alone.
        }
        catch (NotSupportedException)
        {
            // An empty or unreadable body maps by status alone.
        }

        return code switch
        {
            CodeInsufficientData => InsightsErrorCodes.ClvRefitInsufficientData,
            CodeConvergenceFailed => InsightsErrorCodes.ClvRefitConvergenceFailed,
            CodeBatchTooLarge => InsightsErrorCodes.ClvRefitTooManyCustomers,
            _ => ErrorCodeOfStatus(response),
        };
    }

    private static string ErrorCodeOfStatus(HttpResponseMessage response) => response.StatusCode switch
    {
        System.Net.HttpStatusCode.RequestEntityTooLarge => InsightsErrorCodes.ClvRefitTooManyCustomers,
        System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.UnprocessableEntity => InsightsErrorCodes.ScoringServiceRejected,
        _ => InsightsErrorCodes.ScoringServiceUnavailable,
    };
}
