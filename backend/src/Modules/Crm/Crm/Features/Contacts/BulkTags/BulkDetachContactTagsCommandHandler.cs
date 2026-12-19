using Mediator;
using Microsoft.EntityFrameworkCore;
using Parley.Crm.Authorization.Scope;
using Parley.Crm.Contracts.Errors;
using Parley.Crm.Persistence;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Crm.Features.Contacts.BulkTags;

public sealed class BulkDetachContactTagsCommandHandler(CrmDbContext dbContext, IDataScope dataScope)
    : IRequestHandler<BulkDetachContactTagsCommand, Result>
{
    public async ValueTask<Result> Handle(BulkDetachContactTagsCommand command, CancellationToken cancellationToken)
    {
        var scope = await dataScope.ForPermissionAsync(Permissions.ContactsWrite, cancellationToken);
        var contactIds = command.ContactIds.Distinct().ToList();
        var contactCount = await ContactScopeFilter.Apply(
                dbContext.Contacts.Where(contact => contactIds.Contains(contact.Id)),
                scope)
            .CountAsync(cancellationToken);
        if (contactCount != contactIds.Count)
        {
            return Result.Failure(Error.NotFound(CrmErrorCodes.ContactNotFound));
        }

        var tagIds = command.TagIds.Distinct().ToList();
        var tagCount = await dbContext.Tags.CountAsync(tag => tagIds.Contains(tag.Id), cancellationToken);
        if (tagCount != tagIds.Count)
        {
            return Result.Failure(Error.NotFound(CrmErrorCodes.TagNotFound));
        }

        await dbContext.ContactTags
            .Where(link => contactIds.Contains(link.ContactId) && tagIds.Contains(link.TagId))
            .ExecuteDeleteAsync(cancellationToken);
        return Result.Success();
    }
}
