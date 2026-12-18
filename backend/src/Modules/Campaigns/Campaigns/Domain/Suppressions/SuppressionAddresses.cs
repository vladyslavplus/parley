using MimeKit;
using Parley.Campaigns.Shared;

namespace Parley.Campaigns.Domain.Suppressions;

/// <summary>
/// Normalization and validation of an address for suppression matching. Normalization is the same rule the CRM applies
/// to its stored address (trim, then lowercase), so a suppression written from a recipient matches the contact at the freeze.
/// </summary>
public static class SuppressionAddresses
{
    /// <summary>Normalized address, or null when the address is blank.</summary>
    public static string? Normalize(string? address)
    {
        var trimmed = address?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed.ToLowerInvariant();
    }

    /// <summary>True when the value is a single bare email address within the email length limit.</summary>
    public static bool IsValid(string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            return false;
        }

        var trimmed = address.Trim();
        if (trimmed.Length > CampaignsLimits.EmailMaximumLength
            || !MailboxAddress.TryParse(trimmed, out var mailbox)
            || !string.Equals(mailbox.Address, trimmed, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var at = mailbox.Address.IndexOf('@');
        return at > 0
            && at < mailbox.Address.Length - 1
            && mailbox.Address.IndexOf('@', at + 1) < 0;
    }
}
