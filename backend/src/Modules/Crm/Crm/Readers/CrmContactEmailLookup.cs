using Microsoft.EntityFrameworkCore;
using Parley.Crm.Contracts.Recipients;
using Parley.Crm.Persistence;

namespace Parley.Crm.Readers;

/// <summary>Resolves a live contact by its normalized email address, for the current organization.</summary>
public sealed class CrmContactEmailLookup(CrmDbContext dbContext) : ICrmContactEmailLookup
{
    public Task<Guid?> FindContactIdByNormalizedEmailAsync(string emailNormalized, CancellationToken cancellationToken) =>
        dbContext.Contacts
            .AsNoTracking()
            .Where(contact => contact.DeletedAt == null && contact.EmailNormalized == emailNormalized)
            .Select(contact => (Guid?)contact.Id)
            .FirstOrDefaultAsync(cancellationToken);
}
