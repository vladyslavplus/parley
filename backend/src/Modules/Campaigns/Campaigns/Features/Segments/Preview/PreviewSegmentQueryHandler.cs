using Mediator;
using Microsoft.EntityFrameworkCore;
using Parley.Campaigns.Contracts.Errors;
using Parley.Campaigns.Features.Segments.Shared;
using Parley.Campaigns.Persistence;
using Parley.Campaigns.Shared;
using Parley.Crm.Contracts.Audience;
using Parley.SharedKernel.Results;

namespace Parley.Campaigns.Features.Segments.Preview;

/// <summary>
/// Counts the eligible contacts a definition selects through the SQL-compiled CRM audience filter, the same path the
/// campaign audience freeze uses. Custom field filters are validated against the organization's definitions first, and a
/// score filter before its scores exist is reported with its own code.
/// </summary>
public sealed class PreviewSegmentQueryHandler(
    CampaignsDbContext dbContext,
    ICrmAudienceReader audienceReader,
    SegmentAudienceCompiler audienceCompiler,
    SegmentCustomFieldValidator customFieldValidator,
    TimeProvider timeProvider)
    : IRequestHandler<PreviewSegmentQuery, Result<SegmentPreviewView>>
{
    public async ValueTask<Result<SegmentPreviewView>> Handle(PreviewSegmentQuery query, CancellationToken cancellationToken)
    {
        IReadOnlyList<Guid>? manualMemberIds = null;
        if (query.SegmentId is { } segmentId)
        {
            var live = await dbContext.Segments
                .AsNoTracking()
                .AnyAsync(segment => segment.Id == segmentId && segment.ArchivedAt == null, cancellationToken);
            if (!live)
            {
                return Result<SegmentPreviewView>.Failure(Error.NotFound(CampaignsErrorCodes.SegmentNotFound));
            }

            manualMemberIds = await dbContext.SegmentMembers
                .AsNoTracking()
                .Where(member => member.SegmentId == segmentId)
                .Select(member => member.ContactId)
                .ToListAsync(cancellationToken);
        }

        var definition = SegmentDefinitionRules.Normalize(query.Definition);
        if (await customFieldValidator.ValidateAsync(definition, allowArchived: true, cancellationToken) is { } customFieldError)
        {
            return Result<SegmentPreviewView>.Failure(customFieldError);
        }

        var compiled = await audienceCompiler.CompileAsync(
            definition,
            timeProvider.GetUtcNow().UtcDateTime,
            requireScoreAvailability: true,
            cancellationToken,
            manualMemberIds);
        if (compiled.Value is not { } filter)
        {
            return Result<SegmentPreviewView>.Failure(compiled.Error!);
        }

        var preview = await audienceReader.CountAndSampleEligibleAsync(
            filter,
            CampaignsLimits.SegmentPreviewSampleSize,
            cancellationToken);
        return Result<SegmentPreviewView>.Success(new SegmentPreviewView(preview.Count, preview.Sample));
    }
}
