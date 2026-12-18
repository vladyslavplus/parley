using System.Globalization;
using System.Text;
using AwesomeAssertions;
using Parley.Campaigns.Domain.Webhooks;
using Xunit;

namespace Parley.UnitTests.Campaigns.Webhooks;

public sealed class DeliveryWebhookSignatureTests
{
    private const string Secret = "whsec_0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private static readonly byte[] Body = Encoding.UTF8.GetBytes("""{"eventId":"evt-1","eventType":"hard_bounce","email":"a@b.test"}""");

    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000);

    private static string Timestamp(long offsetSeconds = 0) =>
        (Now.ToUnixTimeSeconds() + offsetSeconds).ToString(CultureInfo.InvariantCulture);

    [Fact]
    public void Compute_MatchesTheRawBodyAndTimestamp()
    {
        var signature = DeliveryWebhookSignature.Compute(Secret, Timestamp(), Body);

        signature.Should().StartWith(DeliveryWebhookHeaders.SignaturePrefix);
        signature.Should().HaveLength(DeliveryWebhookHeaders.SignaturePrefix.Length + 64);
        DeliveryWebhookSignature.Matches(Secret, Timestamp(), Body, signature).Should().BeTrue();
    }

    [Fact]
    public void Matches_RejectsAWrongSecret()
    {
        var signature = DeliveryWebhookSignature.Compute(Secret, Timestamp(), Body);

        DeliveryWebhookSignature.Matches(Secret + "x", Timestamp(), Body, signature).Should().BeFalse();
    }

    [Fact]
    public void Matches_RejectsATamperedBody()
    {
        var signature = DeliveryWebhookSignature.Compute(Secret, Timestamp(), Body);
        var tampered = Encoding.UTF8.GetBytes("""{"eventId":"evt-1","eventType":"complaint","email":"a@b.test"}""");

        DeliveryWebhookSignature.Matches(Secret, Timestamp(), tampered, signature).Should().BeFalse();
    }

    [Fact]
    public void Matches_RejectsATamperedTimestamp()
    {
        var signature = DeliveryWebhookSignature.Compute(Secret, Timestamp(), Body);

        DeliveryWebhookSignature.Matches(Secret, Timestamp(1), Body, signature).Should().BeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    [InlineData("v1=")]
    [InlineData("v1=xyz")]
    [InlineData("v1=0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcde")]
    [InlineData("v1=gggggggggggggggggggggggggggggggggggggggggggggggggggggggggggggggg")]
    public void Matches_RejectsMalformedSignatureValues(string? presented)
    {
        DeliveryWebhookSignature.Matches(Secret, Timestamp(), Body, presented).Should().BeFalse();
    }

    [Fact]
    public void TryParseTimestamp_AcceptsInstantsInsideAndAtTheReplayWindowBoundary()
    {
        var window = TimeSpan.FromMinutes(5);

        DeliveryWebhookSignature.TryParseTimestamp(Timestamp(), Now, window, out var exact).Should().BeTrue();
        exact.Should().Be(Now);
        DeliveryWebhookSignature.TryParseTimestamp(Timestamp(-(long)window.TotalSeconds), Now, window, out _).Should().BeTrue();
        DeliveryWebhookSignature.TryParseTimestamp(Timestamp((long)window.TotalSeconds), Now, window, out _).Should().BeTrue();
    }

    [Fact]
    public void TryParseTimestamp_RejectsExpiredAndFutureInstantsOutsideTheReplayWindow()
    {
        var window = TimeSpan.FromMinutes(5);

        DeliveryWebhookSignature.TryParseTimestamp(Timestamp(-(long)window.TotalSeconds - 1), Now, window, out _).Should().BeFalse();
        DeliveryWebhookSignature.TryParseTimestamp(Timestamp((long)window.TotalSeconds + 1), Now, window, out _).Should().BeFalse();
        DeliveryWebhookSignature.TryParseTimestamp(null, Now, window, out _).Should().BeFalse();
        DeliveryWebhookSignature.TryParseTimestamp("not-a-number", Now, window, out _).Should().BeFalse();
    }
}
