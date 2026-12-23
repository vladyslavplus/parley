using Mediator;
using Microsoft.EntityFrameworkCore;
using Parley.Campaigns.Contracts.Errors;
using Parley.Campaigns.Domain.Segments;
using Parley.Campaigns.Features.Segments.Shared;
using Parley.Campaigns.Persistence;
using Parley.Campaigns.Shared;
using Parley.Crm.Contracts.Audience;
using Parley.SharedKernel.Persistence.Concurrency;
using Parley.SharedKernel.Results;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Campaigns.Features.Segments.Members;

public sealed class AddSegmentMembersCommandHandler(
    CampaignsDbContext dbContext,
    ICrmContactExistenceChecker contactExistence,
    ITenantContext tenantContext,
    TimeProvider timeProvider) : IRequestHandler<AddSegmentMembersCommand, Result<SegmentMembersUpdateView>>
{
    private const int MaximumInsertAttempts = 2;

    public async ValueTask<Result<SegmentMembersUpdateView>> Handle(
        AddSegmentMembersCommand command,
        CancellationToken cancellationToken)
    {
        var segmentExists = await dbContext.Segments
            .AsNoTracking()
            .AnyAsync(segment => segment.Id == command.SegmentId && segment.ArchivedAt == null, cancellationToken);
        if (!segmentExists)
        {
            return Result<SegmentMembersUpdateView>.Failure(Error.NotFound(CampaignsErrorCodes.SegmentNotFound));
        }

        var contactIds = command.ContactIds.Distinct().ToList();
        if (!await contactExistence.AllExistInScopeAsync(contactIds, cancellationToken))
        {
            return Result<SegmentMembersUpdateView>.Failure(Error.NotFound(CampaignsErrorCodes.SegmentContactNotFound));
        }

        var addedAt = timeProvider.GetUtcNow().UtcDateTime;
        for (var attempt = 1; ; attempt++)
        {
            var existingIds = await dbContext.SegmentMembers
                .AsNoTracking()
                .Where(member => member.SegmentId == command.SegmentId && contactIds.Contains(member.ContactId))
                .Select(member => member.ContactId)
                .ToListAsync(cancellationToken);
            var existing = existingIds.ToHashSet();
            var toAdd = contactIds.Where(contactId => !existing.Contains(contactId)).ToList();
            var existingTotal = await dbContext.SegmentMembers
                .AsNoTracking()
                .CountAsync(member => member.SegmentId == command.SegmentId, cancellationToken);
            if (existingTotal + toAdd.Count > CampaignsLimits.SegmentMembersMaximumCount)
            {
                return Result<SegmentMembersUpdateView>.Failure(
                    Error.Validation(CampaignsErrorCodes.SegmentMembersLimitExceeded));
            }

            if (toAdd.Count == 0)
            {
                return Result<SegmentMembersUpdateView>.Success(
                    new SegmentMembersUpdateView(command.SegmentId, 0, existingTotal));
            }

            foreach (var contactId in toAdd)
            {
                dbContext.SegmentMembers.Add(
                    new SegmentMember(tenantContext.OrganizationId, command.SegmentId, contactId, addedAt));
            }

            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
                var total = await dbContext.SegmentMembers
                    .AsNoTracking()
                    .CountAsync(member => member.SegmentId == command.SegmentId, cancellationToken);
                return Result<SegmentMembersUpdateView>.Success(
                    new SegmentMembersUpdateView(command.SegmentId, toAdd.Count, total));
            }
            catch (DbUpdateException exception)
                when (attempt < MaximumInsertAttempts
                    && UniqueConstraintViolations.IsViolationOf(exception, CampaignsSchemaNames.SegmentMemberPrimaryKey))
            {
                dbContext.ChangeTracker.Clear();
            }
        }
    }
}
