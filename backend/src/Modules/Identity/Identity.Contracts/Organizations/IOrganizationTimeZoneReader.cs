namespace Parley.Identity.Contracts.Organizations;

/// <summary>
/// Reads the IANA time zone of the current tenant's organization. A user-facing read uses it to evaluate local schedule
/// times; the platform-wide directory is for jobs only.
/// </summary>
public interface IOrganizationTimeZoneReader
{
    /// <summary>The organization time zone name; null when the tenant has no organization row.</summary>
    Task<string?> ReadAsync(CancellationToken cancellationToken);
}
