namespace Parley.Campaigns.Domain.Suppressions;

/// <summary>Why an address is suppressed.</summary>
public static class SuppressionReasons
{
    public const string Unsubscribed = "unsubscribed";

    public const string Manual = "manual";

    public const string HardBounce = "hard_bounce";

    public const string Complaint = "complaint";

    /// <summary>Every reason the module recognizes, in display order.</summary>
    public static IReadOnlyList<string> All { get; } = [Unsubscribed, Manual, HardBounce, Complaint];

    /// <summary>True when the value is one of <see cref="All"/>.</summary>
    public static bool IsKnown(string? value) =>
        value is not null && All.Contains(value, StringComparer.Ordinal);

    /// <summary>True when a suppression with this reason may be removed manually.</summary>
    public static bool IsRemovable(string? value) =>
        value is Manual or HardBounce;
}
