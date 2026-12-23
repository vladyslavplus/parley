using Mediator;
using Microsoft.EntityFrameworkCore;
using Parley.Campaigns.Contracts.Errors;
using Parley.Campaigns.Domain.Campaigns;
using Parley.Campaigns.Domain.Segments;
using Parley.Campaigns.Domain.Targeting;
using Parley.Campaigns.Features.Campaigns.Shared;
using Parley.Campaigns.Features.Segments.Shared;
using Parley.Campaigns.Persistence;
using Parley.Crm.Contracts.Audience;
using Parley.Crm.Contracts.Metrics;
using Parley.Identity.Contracts.Authorization;
using Parley.Insights.Contracts.Scores;
using Parley.SharedKernel.Results;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Campaigns.Features.Campaigns.Prepare;

public sealed class PrepareCampaignCommandHandler(
    CampaignsDbContext dbContext,
    ITenantContext tenantContext,
    ICurrentUser currentUser,
    IPermissionChecker permissions,
    IScoreReader scoreReader,
    ICrmAudienceReader audienceReader,
    SegmentAudienceCompiler audienceCompiler,
    CampaignPrepareScheduler scheduler,
    TimeProvider timeProvider)
    : IRequestHandler<PrepareCampaignCommand, Result<CampaignView>>
{
    public async ValueTask<Result<CampaignView>> Handle(PrepareCampaignCommand command, CancellationToken cancellationToken)
    {
        var campaign = await CampaignLookup.FindTrackedAsync(dbContext, command.Id, cancellationToken);
        if (campaign is null)
        {
            return Result<CampaignView>.Failure(Error.NotFound(CampaignsErrorCodes.CampaignNotFound));
        }

        if (campaign.AudienceFrozenAt is not null)
        {
            return Result<CampaignView>.Failure(Error.Conflict(CampaignsErrorCodes.CampaignAudienceFrozen));
        }

        if (campaign.Status is not (CampaignStatuses.Draft or CampaignStatuses.Preparing or CampaignStatuses.Failed))
        {
            return Result<CampaignView>.Failure(Error.Conflict(CampaignsErrorCodes.CampaignInvalidState));
        }

        if (CampaignTargetingModes.RanksByScore(campaign.TargetingMode)
            && !await permissions.HasPermissionAsync(currentUser.RequireUserId(), tenantContext.OrganizationId, Permissions.InsightsMlRun, cancellationToken))
        {
            return Result<CampaignView>.Failure(Error.Forbidden(CampaignsErrorCodes.CampaignTargetingNotPermitted));
        }

        if (!await dbContext.Templates.AnyAsync(template => template.Id == campaign.TemplateId && template.ArchivedAt == null, cancellationToken))
        {
            return Result<CampaignView>.Failure(Error.NotFound(CampaignsErrorCodes.TemplateNotFound));
        }

        SegmentDefinition? definition = null;
        if (campaign.SegmentId is { } segmentId)
        {
            var stored = await dbContext.Segments
                .AsNoTracking()
                .Where(segment => segment.Id == segmentId && segment.ArchivedAt == null)
                .Select(segment => segment.Definition)
                .FirstOrDefaultAsync(cancellationToken);
            if (stored is null)
            {
                return Result<CampaignView>.Failure(Error.NotFound(CampaignsErrorCodes.SegmentNotFound));
            }

            definition = SegmentDefinitionRules.Normalize(stored);
            if (SegmentAudienceRules.NeedsRfm(definition)
                && !await scoreReader.HasScoresAsync(ScoreKinds.Rfm, cancellationToken))
            {
                return Result<CampaignView>.Failure(Error.Validation(CampaignsErrorCodes.SegmentRfmNotAvailable));
            }

            if (SegmentAudienceRules.NeedsClv(definition)
                && !await scoreReader.HasScoresAsync(ScoreKinds.Clv, cancellationToken))
            {
                return Result<CampaignView>.Failure(Error.Validation(CampaignsErrorCodes.SegmentClvNotAvailable));
            }

            if (SegmentAudienceRules.NeedsUplift(definition)
                && !await scoreReader.HasScoresAsync(ScoreKinds.Uplift, cancellationToken))
            {
                return Result<CampaignView>.Failure(Error.Validation(CampaignsErrorCodes.SegmentUpliftNotAvailable));
            }
        }

        var scoreKind = CampaignTargetingModes.ScoreKindOf(campaign.TargetingMode);
        var requiredScoreKind = scoreKind == ScoreKinds.ExpectedValue ? ScoreKinds.Uplift : scoreKind;
        if (requiredScoreKind is not null && !await scoreReader.HasScoresAsync(requiredScoreKind, cancellationToken))
        {
            return Result<CampaignView>.Failure(Error.Conflict(CampaignsErrorCodes.CampaignScoresUnavailable));
        }

        if (campaign.TargetingMode == CampaignTargetingModes.TopExpectedValue
            && !await HasProfitableRecipientAsync(
                definition ?? new SegmentDefinition(),
                campaign.SegmentId,
                campaign.TargetingShareBps,
                cancellationToken))
        {
            return Result<CampaignView>.Failure(Error.Validation(CampaignsErrorCodes.CampaignNoProfitableRecipients));
        }

        // The inputs are pinned here: every run of this preparation ranks and filters at this instant.
        campaign.Status = CampaignStatuses.Preparing;
        campaign.PrepareAsOf = timeProvider.GetUtcNow().UtcDateTime;
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException)
        {
            return Result<CampaignView>.Failure(Error.Conflict(CampaignsErrorCodes.CampaignVersionConflict));
        }

        // Queued after the commit, so the job always finds a preparing campaign. If the enqueue is lost, the campaign
        // stays preparing and a repeated prepare resumes it.
        scheduler.Schedule(tenantContext.OrganizationId, campaign.Id);

        var view = await CampaignLookup.FindViewAsync(dbContext, campaign.Id, cancellationToken);
        return view is null
            ? Result<CampaignView>.Failure(Error.NotFound(CampaignsErrorCodes.CampaignNotFound))
            : Result<CampaignView>.Success(view);
    }

    /// <summary>
    /// True when the expected-value targeting has at least one profitable non-do-not-disturb contact within the targeting
    /// share. The freeze applies the same rules; the check here answers the prepare call with a stable validation code
    /// instead of queueing a freeze that cannot target anyone.
    /// </summary>
    private async Task<bool> HasProfitableRecipientAsync(
        SegmentDefinition definition,
        Guid? segmentId,
        int? targetingShareBps,
        CancellationToken cancellationToken)
    {
        if (targetingShareBps is not { } shareBps)
        {
            return false;
        }

        IReadOnlyList<Guid>? manualMemberIds = null;
        if (segmentId is { } id)
        {
            manualMemberIds = await dbContext.SegmentMembers
                .AsNoTracking()
                .Where(member => member.SegmentId == id)
                .Select(member => member.ContactId)
                .ToListAsync(cancellationToken);
        }

        var upliftRunId = await scoreReader.ReadLatestScoringRunAsync(ScoreKinds.Uplift, cancellationToken);
        if (upliftRunId is null)
        {
            return false;
        }

        var clvRunId = await scoreReader.ReadLatestScoringRunAsync(ScoreKinds.Clv, cancellationToken);
        var economics = await scoreReader.ReadExpectedValueEconomicsAsync(cancellationToken);
        var rfmDay = await scoreReader.ReadLatestRfmDayAsync(cancellationToken);
        var asOfUtc = timeProvider.GetUtcNow().UtcDateTime;
        var audienceFilter = await audienceCompiler.CompilePinnedAsync(
            definition,
            asOfUtc,
            rfmDay,
            clvRunId,
            upliftRunId,
            cancellationToken,
            manualMemberIds);
        var nonDndCount = 0;
        var positiveCount = 0;
        Guid? afterContactId = null;
        while (true)
        {
            var batch = await audienceReader.ReadEligibleBatchAsync(
                audienceFilter,
                afterContactId,
                CrmCustomerMetricsContract.MaximumBatchSize,
                cancellationToken);
            if (batch.Count == 0)
            {
                break;
            }

            var contactIds = batch.Select(row => row.ContactId).ToList();
            var emails = batch
                .Where(row => row.EmailNormalized is not null)
                .Select(row => row.EmailNormalized!)
                .Distinct()
                .ToList();
            var suppressed = await dbContext.Suppressions.AsNoTracking()
                .Where(suppression => (suppression.ContactId != null && contactIds.Contains(suppression.ContactId.Value))
                    || emails.Contains(suppression.EmailNormalized))
                .Select(suppression => new { suppression.ContactId, suppression.EmailNormalized })
                .ToListAsync(cancellationToken);
            var suppressedContacts = suppressed
                .Where(row => row.ContactId is not null)
                .Select(row => row.ContactId!.Value)
                .ToHashSet();
            var suppressedEmails = suppressed.Select(row => row.EmailNormalized).ToHashSet();
            var eligible = batch
                .Where(row => !suppressedContacts.Contains(row.ContactId)
                    && (row.EmailNormalized is null || !suppressedEmails.Contains(row.EmailNormalized)))
                .ToList();
            if (eligible.Count > 0)
            {
                var expectedValues = await scoreReader.ReadExpectedValuesAsync(
                    eligible.Select(row => row.ContactId).ToList(),
                    rfmDay,
                    upliftRunId,
                    clvRunId,
                    economics,
                    cancellationToken);
                foreach (var row in eligible)
                {
                    if (!expectedValues.TryGetValue(row.ContactId, out var score))
                    {
                        nonDndCount++;
                        continue;
                    }

                    if (score.Segment == UpliftSegmentNames.DoNotDisturb)
                    {
                        continue;
                    }

                    nonDndCount++;
                    if (score.Value > 0m)
                    {
                        positiveCount++;
                    }
                }
            }

            afterContactId = batch[^1].ContactId;
            if (batch.Count < CrmCustomerMetricsContract.MaximumBatchSize)
            {
                break;
            }
        }

        return positiveCount > 0 && TargetingSelector.TargetCount(nonDndCount, shareBps) > 0;
    }
}
