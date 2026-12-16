using System.Globalization;
using System.Text;
using AwesomeAssertions;
using Parley.Crm.Domain.Webhooks;
using Xunit;

namespace Parley.UnitTests.Crm.Webhooks;

public sealed class OrderWebhookSignatureTests
{
    private const string Secret = "whsec_0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private static readonly byte[] Body = Encoding.UTF8.GetBytes("""{"externalRef":"INV-1","totalAmount":10.50}""");

    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000);

    private static string Timestamp(long offsetSeconds = 0) =>
        (Now.ToUnixTimeSeconds() + offsetSeconds).ToString(CultureInfo.InvariantCulture);

    [Fact]
    public void Compute_MatchesTheRawBodyAndTimestamp()
    {
        var signature = OrderWebhookSignature.Compute(Secret, Timestamp(), Body);

        signature.Should().StartWith(OrderWebhookHeaders.SignaturePrefix);
        signature.Should().HaveLength(OrderWebhookHeaders.SignaturePrefix.Length + 64);
        OrderWebhookSignature.Matches(Secret, Timestamp(), Body, signature).Should().BeTrue();
    }

    [Fact]
    public void Matches_RejectsAWrongSecret()
    {
        var signature = OrderWebhookSignature.Compute(Secret, Timestamp(), Body);

        OrderWebhookSignature.Matches(Secret + "x", Timestamp(), Body, signature).Should().BeFalse();
    }

    [Fact]
    public void Matches_RejectsATamperedBody()
    {
        var signature = OrderWebhookSignature.Compute(Secret, Timestamp(), Body);
        var tampered = Encoding.UTF8.GetBytes("""{"externalRef":"INV-1","totalAmount":99.99}""");

        OrderWebhookSignature.Matches(Secret, Timestamp(), tampered, signature).Should().BeFalse();
    }

    [Fact]
    public void Matches_RejectsATamperedTimestamp()
    {
        var signature = OrderWebhookSignature.Compute(Secret, Timestamp(), Body);

        OrderWebhookSignature.Matches(Secret, Timestamp(1), Body, signature).Should().BeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    [InlineData("sha256=")]
    [InlineData("sha256=xyz")]
    [InlineData("sha256=0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcde")]
    [InlineData("sha256=gggggggggggggggggggggggggggggggggggggggggggggggggggggggggggggggg")]
    public void Matches_RejectsMalformedSignatureValues(string? presented)
    {
        OrderWebhookSignature.Matches(Secret, Timestamp(), Body, presented).Should().BeFalse();
    }

    [Fact]
    public void TryParseTimestamp_AcceptsInstantsInsideAndAtTheReplayWindowBoundary()
    {
        var window = TimeSpan.FromMinutes(5);

        OrderWebhookSignature.TryParseTimestamp(Timestamp(), Now, window, out var exact).Should().BeTrue();
        exact.Should().Be(Now);
        OrderWebhookSignature.TryParseTimestamp(Timestamp(-(long)window.TotalSeconds), Now, window, out _).Should().BeTrue();
        OrderWebhookSignature.TryParseTimestamp(Timestamp((long)window.TotalSeconds), Now, window, out _).Should().BeTrue();
    }

    [Fact]
    public void TryParseTimestamp_RejectsExpiredAndFutureInstantsOutsideTheReplayWindow()
    {
        var window = TimeSpan.FromMinutes(5);

        OrderWebhookSignature.TryParseTimestamp(Timestamp(-(long)window.TotalSeconds - 1), Now, window, out _).Should().BeFalse();
        OrderWebhookSignature.TryParseTimestamp(Timestamp((long)window.TotalSeconds + 1), Now, window, out _).Should().BeFalse();
        OrderWebhookSignature.TryParseTimestamp(null, Now, window, out _).Should().BeFalse();
        OrderWebhookSignature.TryParseTimestamp("not-a-number", Now, window, out _).Should().BeFalse();
    }
}
