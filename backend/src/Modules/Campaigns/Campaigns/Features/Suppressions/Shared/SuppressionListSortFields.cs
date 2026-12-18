namespace Parley.Campaigns.Features.Suppressions.Shared;

/// <summary>Sort fields accepted by the suppression list. Ties are broken by identifier.</summary>
public static class SuppressionListSortFields
{
    /// <summary>Instant the address was suppressed. Default.</summary>
    public const string SuppressedAt = "suppressed_at";

    /// <summary>Normalized email address.</summary>
    public const string Email = "email";

    public static IReadOnlyList<string> Values { get; } = [SuppressedAt, Email];

    public static bool IsValid(string? value) =>
        string.IsNullOrEmpty(value) || value is SuppressedAt or Email;
}
