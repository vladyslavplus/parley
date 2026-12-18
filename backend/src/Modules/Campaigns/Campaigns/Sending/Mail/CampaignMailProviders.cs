namespace Parley.Campaigns.Sending.Mail;

/// <summary>Delivery providers the campaign mail sender can be configured to use.</summary>
public static class CampaignMailProviders
{
    public const string Smtp = "Smtp";

    public const string Resend = "Resend";

    public static IReadOnlyList<string> All { get; } = [Smtp, Resend];

    public static bool IsKnown(string? value) =>
        value is not null && All.Contains(value, StringComparer.Ordinal);
}
