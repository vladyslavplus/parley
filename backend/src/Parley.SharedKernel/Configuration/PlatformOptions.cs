namespace Parley.SharedKernel.Configuration;

/// <summary>
/// Settings every module reads: the public web address and the migration switch. Bind to the <c>Platform</c> section.
/// </summary>
public sealed class PlatformOptions
{
    public const string SectionName = "Platform";

    /// <summary>
    /// Absolute origin of the web app. Account emails, Telegram messages and campaign unsubscribe pages link to its pages.
    /// Environment variable: <c>Platform__PublicWebBaseUrl</c>.
    /// </summary>
    public string PublicWebBaseUrl { get; set; } = string.Empty;

    /// <summary>
    /// Applies pending migrations of every module when the host starts. Honored only in the Development environment; other
    /// environments migrate through a deployment step.
    /// </summary>
    public bool ApplyMigrationsOnStartup { get; set; }
}
