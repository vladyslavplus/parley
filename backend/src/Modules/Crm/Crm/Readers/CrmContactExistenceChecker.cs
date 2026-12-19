using Microsoft.EntityFrameworkCore;
using Parley.Crm.Authorization.Scope;
using Parley.Crm.Contracts.Audience;
using Parley.Crm.Persistence;
using Parley.Identity.Contracts.Authorization;

namespace Parley.Crm.Readers;

public sealed class CrmContactExistenceChecker(CrmDbContext dbContext, IDataScope dataScope) : ICrmContactExistenceChecker
{
    public async Task<bool> AllExistInScopeAsync(IReadOnlyCollection<Guid> contactIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(contactIds);
        var distinctIds = contactIds.Distinct().ToList();
        if (distinctIds.Count == 0)
        {
            return true;
        }

        var scope = await dataScope.ForPermissionAsync(Permissions.ContactsRead, cancellationToken);
        var count = await ContactScopeFilter.Apply(
                dbContext.Contacts.AsNoTracking().Where(contact => distinctIds.Contains(contact.Id)),
                scope)
            .CountAsync(cancellationToken);
        return count == distinctIds.Count;
    }
}
