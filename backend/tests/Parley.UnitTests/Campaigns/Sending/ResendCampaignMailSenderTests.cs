using System.Net;
using System.Text.Json;
using AwesomeAssertions;
using MimeKit;
using Parley.Campaigns.Options;
using Parley.Campaigns.Sending.Mail;
using Xunit;

namespace Parley.UnitTests.Campaigns.Sending;

public sealed class ResendCampaignMailSenderTests
{
    private const string ApiKey = "re_test_key";

    private const string BaseUrl = "https://api.resend.com/";

    private const string FromAddress = "no-reply@parley.test";

    private const string FromName = "Parley";

    private static readonly CampaignMailMessage Message = new(
        "msg-123@parley.test",
        "recipient@example.test",
        "Hello from Parley",
        "<p>Hi there</p>",
        "Hi there",
        "https://api.parley.test/unsubscribe?token=abc",
        "en");

    [Fact]
    public async Task SendAsync_PostsTheMessageWithHeaders_AndReturnsAcceptedFor2xx()
    {
        string? method = null;
        Uri? uri = null;
        string? authorization = null;
        string? idempotencyKey = null;
        string? body = null;
        string? clientName = null;
        var handler = new DelegateHandler(async (request, cancellationToken) =>
        {
            method = request.Method.Method;
            uri = request.RequestUri;
            authorization = request.Headers.Authorization?.ToString();
            idempotencyKey = request.Headers.GetValues("Idempotency-Key").Single();
            body = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var sender = CreateSender(handler, name => clientName = name);

        var outcome = await sender.SendAsync(Message, TestContext.Current.CancellationToken);

        outcome.Should().Be(CampaignMailOutcome.Accepted);
        clientName.Should().Be(CampaignsHttpClients.Resend);
        method.Should().Be("POST");
        uri.Should().Be(new Uri(BaseUrl + "emails"));
        authorization.Should().Be($"Bearer {ApiKey}");
        idempotencyKey.Should().Be(Message.MessageId);

        using var document = JsonDocument.Parse(body!);
        var root = document.RootElement;
        var from = root.GetProperty("from").GetString();
        from.Should().Be(new MailboxAddress(FromName, FromAddress).ToString());
        var fromMailbox = MailboxAddress.Parse(from!);
        fromMailbox.Name.Should().Be(FromName);
        fromMailbox.Address.Should().Be(FromAddress);
        root.GetProperty("to").EnumerateArray().Select(item => item.GetString()).Should().Equal(Message.ToAddress);
        root.GetProperty("subject").GetString().Should().Be(Message.Subject);
        root.GetProperty("html").GetString().Should().Be(Message.HtmlBody);
        root.GetProperty("text").GetString().Should().Be(Message.PlainTextBody);
        var headers = root.GetProperty("headers");
        headers.GetProperty("Message-ID").GetString().Should().Be($"<{Message.MessageId}>");
        headers.GetProperty("List-Unsubscribe").GetString().Should().Be($"<{Message.OneClickUnsubscribeUrl}>");
        headers.GetProperty("List-Unsubscribe-Post").GetString().Should().Be("List-Unsubscribe=One-Click");
        headers.GetProperty("Content-Language").GetString().Should().Be(Message.Locale);
    }

    [Fact]
    public async Task SendAsync_UsesBareFromAddressWhenFromNameIsEmpty()
    {
        string? body = null;
        var handler = new DelegateHandler(async (request, cancellationToken) =>
        {
            body = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var sender = CreateSender(handler, fromName: string.Empty);

        var outcome = await sender.SendAsync(Message, TestContext.Current.CancellationToken);

        outcome.Should().Be(CampaignMailOutcome.Accepted);
        using var document = JsonDocument.Parse(body!);
        document.RootElement.GetProperty("from").GetString().Should().Be(FromAddress);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, CampaignMailOutcome.Accepted)]
    [InlineData(HttpStatusCode.Accepted, CampaignMailOutcome.Accepted)]
    [InlineData(HttpStatusCode.BadRequest, CampaignMailOutcome.NotAccepted)]
    [InlineData(HttpStatusCode.UnprocessableEntity, CampaignMailOutcome.NotAccepted)]
    [InlineData(HttpStatusCode.TooManyRequests, CampaignMailOutcome.NotAccepted)]
    [InlineData(HttpStatusCode.RequestTimeout, CampaignMailOutcome.Unknown)]
    [InlineData(HttpStatusCode.InternalServerError, CampaignMailOutcome.Unknown)]
    [InlineData(HttpStatusCode.BadGateway, CampaignMailOutcome.Unknown)]
    public async Task SendAsync_MapsHttpStatusToOutcome(HttpStatusCode status, CampaignMailOutcome expected)
    {
        var handler = new DelegateHandler((_, _) => Task.FromResult(new HttpResponseMessage(status)));

        var outcome = await CreateSender(handler).SendAsync(Message, TestContext.Current.CancellationToken);

        outcome.Should().Be(expected);
    }

    [Theory]
    [InlineData(HttpRequestError.NameResolutionError, CampaignMailOutcome.NotAccepted)]
    [InlineData(HttpRequestError.ConnectionError, CampaignMailOutcome.NotAccepted)]
    [InlineData(HttpRequestError.SecureConnectionError, CampaignMailOutcome.NotAccepted)]
    [InlineData(HttpRequestError.ProxyTunnelError, CampaignMailOutcome.NotAccepted)]
    [InlineData(HttpRequestError.Unknown, CampaignMailOutcome.Unknown)]
    [InlineData(HttpRequestError.ResponseEnded, CampaignMailOutcome.Unknown)]
    public async Task SendAsync_MapsTransportErrorToOutcome(HttpRequestError error, CampaignMailOutcome expected)
    {
        var handler = new DelegateHandler((_, _) => throw new HttpRequestException(error, "transport failure"));

        var outcome = await CreateSender(handler).SendAsync(Message, TestContext.Current.CancellationToken);

        outcome.Should().Be(expected);
    }

    [Fact]
    public async Task SendAsync_ReturnsUnknownOnTimeout()
    {
        var handler = new DelegateHandler((_, _) => throw new TaskCanceledException("request timed out"));

        var outcome = await CreateSender(handler).SendAsync(Message, CancellationToken.None);

        outcome.Should().Be(CampaignMailOutcome.Unknown);
    }

    [Fact]
    public async Task SendAsync_RethrowsCallerCancellation()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var handler = new DelegateHandler((_, cancellationToken) => Task.FromCanceled<HttpResponseMessage>(cancellationToken));
        var sender = CreateSender(handler);

        var act = () => sender.SendAsync(Message, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    private static ResendCampaignMailSender CreateSender(
        HttpMessageHandler handler,
        Action<string>? onCreate = null,
        string fromName = FromName)
    {
        var options = new CampaignsMailOptions
        {
            Provider = CampaignMailProviders.Resend,
            ResendBaseUrl = BaseUrl,
            ResendApiKey = ApiKey,
            FromAddress = FromAddress,
            FromName = fromName,
            Timeout = TimeSpan.FromSeconds(5),
        };
        var client = new HttpClient(handler)
        {
            BaseAddress = new Uri(BaseUrl),
            Timeout = options.Timeout,
        };
        var factory = new StubHttpClientFactory(client, onCreate);
        return new ResendCampaignMailSender(factory, Microsoft.Extensions.Options.Options.Create(options));
    }

    private sealed class StubHttpClientFactory(HttpClient client, Action<string>? onCreate) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
        {
            onCreate?.Invoke(name);
            return client;
        }
    }

    private sealed class DelegateHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) => respond(request, cancellationToken);
    }
}
