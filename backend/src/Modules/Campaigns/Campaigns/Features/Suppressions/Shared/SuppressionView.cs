namespace Parley.Campaigns.Features.Suppressions.Shared;

/// <summary>One suppression row: the address, why it was suppressed and when.</summary>
/// <param name="Id">Identifier of the suppression.</param>
/// <param name="ContactId">Linked live CRM contact, or null when no live contact has the address.</param>
/// <param name="Email">Normalized address the suppression applies to.</param>
/// <param name="Reason">One of <see cref="Domain.Suppressions.SuppressionReasons.All"/>.</param>
/// <param name="SuppressedAt">Instant the address was suppressed, UTC.</param>
public sealed record SuppressionView(
    Guid Id,
    Guid? ContactId,
    string Email,
    string Reason,
    DateTime SuppressedAt);
