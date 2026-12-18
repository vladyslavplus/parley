using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using MimeKit;
using Parley.Campaigns.Options;

namespace Parley.Campaigns.Sending.Mail;

/// <summary>
/// Real HTTP sender of the campaigns module, calling the Resend email API. A definitive 4xx rejection (except a timeout)
/// and a connection failure before the request reaches the server report <see cref="CampaignMailOutcome.NotAccepted"/>;
/// a timeout, a server error or any uncertain transport failure reports <see cref="CampaignMailOutcome.Unknown"/> so a
/// message is never retried after it may have been queued.
/// </summary>
public sealed class ResendCampaignMailSender(
    IHttpClientFactory httpClientFactory,
    IOptions<CampaignsMailOptions> options) : ICampaignMailSender
{
    private const string EmailsPath = "emails";

    private const string AuthorizationScheme = "Bearer";

    private const string IdempotencyKeyHeader = "Idempotency-Key";

    private const string MessageIdHeader = "Message-ID";

    private const string UnsubscribeHeader = "List-Unsubscribe";

    private const string UnsubscribePostHeader = "List-Unsubscribe-Post";

    private const string OneClickValue = "List-Unsubscribe=One-Click";

    private const string ContentLanguageHeader = "Content-Language";

    private readonly CampaignsMailOptions _options = options.Value;

    public async Task<CampaignMailOutcome> SendAsync(CampaignMailMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        var client = httpClientFactory.CreateClient(CampaignsHttpClients.Resend);
        client.Timeout = _options.Timeout;
        using var request = BuildRequest(message);

        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(request, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (HttpRequestException exception) when (IsPreSendFailure(exception))
        {
            return CampaignMailOutcome.NotAccepted;
        }
        catch (HttpRequestException)
        {
            return CampaignMailOutcome.Unknown;
        }
        catch (OperationCanceledException)
        {
            return CampaignMailOutcome.Unknown;
        }

        using (response)
        {
            var status = response.StatusCode;
            if (status is >= HttpStatusCode.OK and < HttpStatusCode.MultipleChoices)
            {
                return CampaignMailOutcome.Accepted;
            }

            if (status == HttpStatusCode.RequestTimeout)
            {
                return CampaignMailOutcome.Unknown;
            }

            return status is >= HttpStatusCode.BadRequest and < HttpStatusCode.InternalServerError
                ? CampaignMailOutcome.NotAccepted
                : CampaignMailOutcome.Unknown;
        }
    }

    private static bool IsPreSendFailure(HttpRequestException exception) =>
        exception.HttpRequestError is HttpRequestError.NameResolutionError
            or HttpRequestError.ConnectionError
            or HttpRequestError.SecureConnectionError
            or HttpRequestError.ProxyTunnelError;

    private HttpRequestMessage BuildRequest(CampaignMailMessage message)
    {
        var from = string.IsNullOrWhiteSpace(_options.FromName)
            ? _options.FromAddress
            : new MailboxAddress(_options.FromName, _options.FromAddress).ToString();
        var payload = new ResendEmailRequest(
            from,
            [message.ToAddress],
            message.Subject,
            message.HtmlBody,
            message.PlainTextBody,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [MessageIdHeader] = $"<{message.MessageId}>",
                [UnsubscribeHeader] = $"<{message.OneClickUnsubscribeUrl}>",
                [UnsubscribePostHeader] = OneClickValue,
                [ContentLanguageHeader] = message.Locale,
            });
        var request = new HttpRequestMessage(HttpMethod.Post, new Uri(new Uri(_options.ResendBaseUrl), EmailsPath))
        {
            Content = JsonContent.Create(payload),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue(AuthorizationScheme, _options.ResendApiKey);
        request.Headers.TryAddWithoutValidation(IdempotencyKeyHeader, message.MessageId);
        return request;
    }

    private sealed record ResendEmailRequest(
        [property: JsonPropertyName("from")] string From,
        [property: JsonPropertyName("to")] string[] To,
        [property: JsonPropertyName("subject")] string Subject,
        [property: JsonPropertyName("html")] string Html,
        [property: JsonPropertyName("text")] string Text,
        [property: JsonPropertyName("headers")] IReadOnlyDictionary<string, string> Headers);
}
