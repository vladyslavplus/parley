namespace Parley.SharedKernel.Configuration;

/// <summary>Checks web addresses read from configuration.</summary>
public static class WebAddresses
{
    /// <summary>True when the value is set, is not a placeholder, and is an absolute http or https address.</summary>
    public static bool IsAbsoluteHttp(string? value) =>
        ConfigurationPlaceholders.IsSet(value)
        && Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}
