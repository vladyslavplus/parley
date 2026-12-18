namespace Parley.Crm.Contracts.Recipients;

/// <summary>
/// Resolves a live CRM contact of the current organization by its normalized email address. Used by the campaigns
/// module when a suppression is created outside the CRM so the contact-level suppression invariant holds.
/// </summary>
public interface ICrmContactEmailLookup
{
    /// <summary>The identifier of the live contact with the normalized address, or null when no live contact has it.</summary>
    Task<Guid?> FindContactIdByNormalizedEmailAsync(string emailNormalized, CancellationToken cancellationToken);
}
