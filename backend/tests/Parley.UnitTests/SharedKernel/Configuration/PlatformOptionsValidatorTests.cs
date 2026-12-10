using AwesomeAssertions;
using Parley.SharedKernel.Configuration;
using Xunit;

namespace Parley.UnitTests.SharedKernel.Configuration;

public sealed class PlatformOptionsValidatorTests
{
    private const string PlaceholderAddress = "<public_web_base_url>";

    private const string PublicWebAddress = "https://app.parley.test";

    [Fact]
    public void PlaceholderPublicWebBaseUrl_IsRejected()
    {
        var validator = new PlatformOptionsValidator();

        var result = validator.Validate(null, new PlatformOptions { PublicWebBaseUrl = PlaceholderAddress });

        result.Failed.Should().BeTrue();
    }

    [Fact]
    public void AbsoluteHttpsPublicWebBaseUrl_IsAccepted()
    {
        var validator = new PlatformOptionsValidator();

        var result = validator.Validate(null, new PlatformOptions { PublicWebBaseUrl = PublicWebAddress });

        result.Succeeded.Should().BeTrue();
    }
}
