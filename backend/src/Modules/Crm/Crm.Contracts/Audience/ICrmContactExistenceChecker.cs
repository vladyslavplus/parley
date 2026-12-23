namespace Parley.Crm.Contracts.Audience;

/// <summary>Verifies that every listed contact exists as a live contact inside the caller's read scope.</summary>
public interface ICrmContactExistenceChecker
{
    /// <summary>True when every distinct contact identifier names a live contact in the caller's contacts read scope.</summary>
    Task<bool> AllExistInScopeAsync(IReadOnlyCollection<Guid> contactIds, CancellationToken cancellationToken);
}
