using Microsoft.Extensions.Options;

namespace Parley.SharedKernel.Configuration;

/// <summary>
/// Startup validation for <see cref="PlatformOptions"/>. The public web address is required in every environment.
/// </summary>
public sealed class PlatformOptionsValidator : IValidateOptions<PlatformOptions>
{
    public ValidateOptionsResult Validate(string? name, PlatformOptions options) =>
        WebAddresses.IsAbsoluteHttp(options.PublicWebBaseUrl)
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail("Platform public web base URL must be an absolute http or https address and must not be a placeholder. Set Platform__PublicWebBaseUrl.");
}
