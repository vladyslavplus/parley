using MailKit.Security;
using Parley.Campaigns.Sending.Mail;

namespace Parley.Campaigns.Options;

/// <summary>
/// Mail settings of the campaign sender. The campaigns module binds the same <c>Email</c> section as the notifications
/// sender, with its own type: modules share configuration keys, never types. Validated on start.
/// </summary>
public sealed class CampaignsMailOptions
{
    public const string SectionName = "Email";

    public const int MinimumPort = 1;

    public const int MaximumPort = 65535;

    /// <summary>Default Resend API base address.</summary>
    public const string DefaultResendBaseUrl = "https://api.resend.com/";

    /// <summary>Mail provider: <c>Smtp</c> (default) or <c>Resend</c>.</summary>
    public string Provider { get; set; } = CampaignMailProviders.Smtp;

    /// <summary>SMTP server host. Environment data: configuration must set it.</summary>
    public string Host { get; set; } = string.Empty;

    /// <summary>SMTP server port. Environment data: zero until configuration sets it.</summary>
    public int Port { get; set; }

    /// <summary>Sender address. Environment data: configuration must set it.</summary>
    public string FromAddress { get; set; } = string.Empty;

    public string FromName { get; set; } = string.Empty;

    public SecureSocketOptions SecureSocketOption { get; set; } = SecureSocketOptions.None;

    /// <summary>SMTP login. Empty when the server needs no authentication.</summary>
    public string Username { get; set; } = string.Empty;

    /// <summary>SMTP password. Supplied through the environment in real deployments.</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>Resend API base address. Used when <see cref="Provider"/> is <c>Resend</c>.</summary>
    public string ResendBaseUrl { get; set; } = DefaultResendBaseUrl;

    /// <summary>Resend API key. Supplied through the environment when the provider is <c>Resend</c>.</summary>
    public string ResendApiKey { get; set; } = string.Empty;

    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);
}
