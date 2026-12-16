using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Parley.Campaigns.Contracts.Errors;
using Parley.Campaigns.Domain.Attribution;
using Parley.Campaigns.Domain.Lift;
using Parley.Campaigns.Options;
using Parley.Campaigns.Persistence;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Results;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Campaigns.Features.Campaigns.Results;

/// <summary>
/// Reads the targeted recipients and their outcomes of a campaign and delegates the chart math to
/// <see cref="CampaignResultChartsCalculator"/>. A missing campaign is not found; a campaign without a computed result or
/// without a send instant answers with no results and empty lists.
/// </summary>
public sealed class GetCampaignResultChartsQueryHandler(
    CampaignsDbContext dbContext,
    IOptions<CampaignsAnalysisOptions> analysisOptions,
    IPermissionChecker permissions,
    ICurrentUser currentUser,
    ITenantContext tenantContext,
    TimeProvider timeProvider) : IRequestHandler<GetCampaignResultChartsQuery, Result<CampaignResultChartsView>>
{
    public async ValueTask<Result<CampaignResultChartsView>> Handle(GetCampaignResultChartsQuery query, CancellationToken cancellationToken)
    {
        var campaign = await dbContext.Campaigns.AsNoTracking()
            .Where(row => row.Id == query.CampaignId)
            .Select(row => new { row.Id, row.StartedAt, row.AttributionWindowDays })
            .FirstOrDefaultAsync(cancellationToken);
        if (campaign is null)
        {
            return Result<CampaignResultChartsView>.Failure(Error.NotFound(CampaignsErrorCodes.CampaignNotFound));
        }

        var withoutResults = new CampaignResultChartsView(campaign.Id, false, false, null, [], []);
        if (campaign.StartedAt is not { } startedAt)
        {
            return Result<CampaignResultChartsView>.Success(withoutResults);
        }

        var result = await dbContext.CampaignResults.AsNoTracking()
            .Where(row => row.CampaignId == campaign.Id)
            .Select(row => new { row.WindowEndsAt, row.ComputedAt })
            .FirstOrDefaultAsync(cancellationToken);
        if (result is null)
        {
            return Result<CampaignResultChartsView>.Success(withoutResults);
        }

        var canViewMl = await permissions.HasPermissionAsync(
            currentUser.RequireUserId(),
            tenantContext.OrganizationId,
            Permissions.InsightsMlView,
            cancellationToken);

        var rows = await (
            from recipient in dbContext.Recipients.AsNoTracking()
            where recipient.CampaignId == campaign.Id && recipient.IsTargeted
            join outcome in dbContext.RecipientOutcomes.AsNoTracking()
                on recipient.Id equals outcome.RecipientId into outcomes
            from outcome in outcomes.DefaultIfEmpty()
            select new
            {
                recipient.Arm,
                recipient.ScoreValue,
                recipient.RankInAudience,
                recipient.ContactId,
                recipient.ScoreKind,
                Converted = outcome != null && outcome.Converted,
                FirstConversionAt = outcome != null ? outcome.FirstConversionAt : null,
            }).ToListAsync(cancellationToken);

        var recipients = rows
            .Select(row => new CampaignResultChartRecipient(
                row.Arm,
                row.ScoreValue,
                row.RankInAudience,
                row.ContactId,
                row.Converted,
                row.FirstConversionAt))
            .ToList();
        var scoreKind = rows.Select(row => row.ScoreKind).FirstOrDefault(kind => kind is not null);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var windowClosed = ResultStatus.IsFinal(result.WindowEndsAt, result.ComputedAt);
        var charts = CampaignResultChartsCalculator.Compute(
            startedAt,
            campaign.AttributionWindowDays,
            now,
            windowClosed,
            analysisOptions.Value.ZAlpha,
            recipients);
        var deciles = canViewMl
            ? charts.Deciles
            : charts.Deciles
                .Select(decile => decile with { ScoreMin = null, ScoreMax = null, ScoreMean = null })
                .ToList();
        return Result<CampaignResultChartsView>.Success(new CampaignResultChartsView(
            campaign.Id,
            true,
            windowClosed,
            scoreKind,
            charts.Series,
            deciles));
    }
}
