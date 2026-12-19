namespace Parley.Crm.Contracts.Audience;

/// <summary>
/// A live contact that passed the audience filter, with the address the campaign freeze snapshots and suppression
/// matching reads. The address is not logged.
/// </summary>
/// <param name="ContactId">The contact.</param>
/// <param name="Email">The address as stored.</param>
/// <param name="EmailNormalized">The address in its normalized (lowercase) form, the form suppressions match on.</param>
public sealed record CrmAudienceRow(
    Guid ContactId,
    string? Email = null,
    string? EmailNormalized = null);
