using Mediator;
using Microsoft.EntityFrameworkCore;
using Parley.Campaigns.Contracts.Errors;
using Parley.Campaigns.Features.Segments.Shared;
using Parley.Campaigns.Persistence;
using Parley.SharedKernel.Results;

namespace Parley.Campaigns.Features.Segments.Members;

public sealed class RemoveSegmentMembersCommandHandler(CampaignsDbContext dbContext)
    : IRequestHandler<RemoveSegmentMembersCommand, Result<SegmentMembersUpdateView>>
{
    public async ValueTask<Result<SegmentMembersUpdateView>> Handle(
        RemoveSegmentMembersCommand command,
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
        var removed = await dbContext.SegmentMembers
            .Where(member => member.SegmentId == command.SegmentId && contactIds.Contains(member.ContactId))
            .ExecuteDeleteAsync(cancellationToken);
        var remaining = await dbContext.SegmentMembers
            .AsNoTracking()
            .CountAsync(member => member.SegmentId == command.SegmentId, cancellationToken);
        return Result<SegmentMembersUpdateView>.Success(
            new SegmentMembersUpdateView(command.SegmentId, removed, remaining));
    }
}
