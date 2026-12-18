using AwesomeAssertions;
using Parley.Campaigns.Domain.Webhooks;
using Xunit;

namespace Parley.UnitTests.Campaigns.Webhooks;

public sealed class DeliveryWebhookSecretTests
{
    [Fact]
    public void Generate_ProducesAPrefixedLowercaseHexSecret()
    {
        var secret = DeliveryWebhookSecret.Generate();

        secret.Should().StartWith(DeliveryWebhookHeaders.SecretPrefixTag);
        secret.Should().HaveLength(DeliveryWebhookHeaders.SecretPrefixTag.Length + 64);
        secret[DeliveryWebhookHeaders.SecretPrefixTag.Length..].Should().MatchRegex("^[0-9a-f]{64}$");
        DeliveryWebhookSecret.PrefixOf(secret).Should().Be(secret[..12]);
    }

    [Fact]
    public void Generate_ProducesDistinctSecrets()
    {
        DeliveryWebhookSecret.Generate().Should().NotBe(DeliveryWebhookSecret.Generate());
    }
}
