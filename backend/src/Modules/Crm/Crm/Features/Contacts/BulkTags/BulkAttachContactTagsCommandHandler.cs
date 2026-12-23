using Mediator;
using Microsoft.EntityFrameworkCore;
using Parley.Crm.Authorization.Scope;
using Parley.Crm.Contracts.Errors;
using Parley.Crm.Domain.Tags;
using Parley.Crm.Persistence;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Persistence.Concurrency;
using Parley.SharedKernel.Results;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Crm.Features.Contacts.BulkTags;

public sealed class BulkAttachContactTagsCommandHandler(
    CrmDbContext dbContext,
    ITenantContext tenantContext,
    IDataScope dataScope) : IRequestHandler<BulkAttachContactTagsCommand, Result>
{
    private const int MaximumAttachAttempts = 2;

    public async ValueTask<Result> Handle(BulkAttachContactTagsCommand command, CancellationToken cancellationToken)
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

        for (var attempt = 1; ; attempt++)
        {
            var existingLinks = await dbContext.ContactTags
                .Where(link => contactIds.Contains(link.ContactId) && tagIds.Contains(link.TagId))
                .Select(link => new { link.ContactId, link.TagId })
                .ToListAsync(cancellationToken);
            var existing = existingLinks
                .Select(link => (link.ContactId, link.TagId))
                .ToHashSet();
            foreach (var contactId in contactIds)
            {
                foreach (var tagId in tagIds)
                {
                    if (!existing.Contains((contactId, tagId)))
                    {
                        dbContext.ContactTags.Add(new ContactTag(tenantContext.OrganizationId, contactId, tagId));
                    }
                }
            }

            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
                return Result.Success();
            }
            catch (DbUpdateException exception)
                when (attempt < MaximumAttachAttempts
                    && UniqueConstraintViolations.IsViolationOf(exception, CrmSchemaNames.ContactTagPrimaryKey))
            {
                dbContext.ChangeTracker.Clear();
            }
        }
    }
}
