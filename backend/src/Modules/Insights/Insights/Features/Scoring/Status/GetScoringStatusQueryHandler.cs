using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Parley.Identity.Contracts.Authorization;
using Parley.Identity.Contracts.Organizations;
using Parley.Insights.Contracts.Scores;
using Parley.Insights.Domain.Calendar;
using Parley.Insights.Domain.Ml;
using Parley.Insights.Features.Scoring.Schedule;
using Parley.Insights.Features.Scoring.Shared;
using Parley.Insights.Options;
using Parley.Insights.Persistence;
using Parley.SharedKernel.Results;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Insights.Features.Scoring.Status;

public sealed class GetScoringStatusQueryHandler(
    InsightsDbContext dbContext,
    IOrganizationTimeZoneReader timeZoneReader,
    IOptions<InsightsScoringScheduleOptions> scheduleOptions,
    IPermissionChecker permissions,
    ICurrentUser currentUser,
    ITenantContext tenantContext,
    TimeProvider timeProvider) : IRequestHandler<GetScoringStatusQuery, Result<ScoringStatusView>>
{
    public async ValueTask<Result<ScoringStatusView>> Handle(GetScoringStatusQuery query, CancellationToken cancellationToken)
    {
        var schedule = scheduleOptions.Value;
        var now = timeProvider.GetUtcNow();
        var setting = await dbContext.MlSettings.AsNoTracking()
            .Select(row => new { row.MlEnabled, row.ActiveUpliftVersion, row.ActiveClvVersion })
            .FirstOrDefaultAsync(cancellationToken);
        var mlEnabled = setting?.MlEnabled ?? false;
        var effective = await ActiveModelResolver.ReadEffectiveAsync(
            dbContext,
            tenantContext.OrganizationId,
            setting?.ActiveUpliftVersion,
            setting?.ActiveClvVersion,
            cancellationToken);
        var ordersChangedAt = await dbContext.DataRefreshRequests.AsNoTracking()
            .Select(row => (DateTime?)row.RequestedAt)
            .FirstOrDefaultAsync(cancellationToken);
        var configuredTimeZone = await timeZoneReader.ReadAsync(cancellationToken);
        var timeZoneId = configuredTimeZone is not null && OrganizationCalendar.IsKnownZone(configuredTimeZone)
            ? configuredTimeZone
            : OrganizationCalendar.UtcTimeZoneId;

        var canViewMl = await permissions.HasPermissionAsync(
            currentUser.RequireUserId(),
            tenantContext.OrganizationId,
            Permissions.InsightsMlView,
            cancellationToken);
        var uplift = await EvaluateKindAsync(ScoreKinds.Uplift, effective.Uplift, mlEnabled, ordersChangedAt, now, timeZoneId, schedule, canViewMl, cancellationToken);
        var clv = await EvaluateKindAsync(ScoreKinds.Clv, effective.Clv, mlEnabled, ordersChangedAt, now, timeZoneId, schedule, canViewMl, cancellationToken);
        return Result<ScoringStatusView>.Success(new ScoringStatusView(
            mlEnabled,
            schedule.Enabled,
            schedule.DailyRunLocalHour,
            ordersChangedAt,
            uplift,
            clv));
    }

    private async Task<ScoringKindStatusView> EvaluateKindAsync(
        string kind,
        string? effectiveVersion,
        bool mlEnabled,
        DateTime? ordersChangedAt,
        DateTimeOffset now,
        string timeZoneId,
        InsightsScoringScheduleOptions schedule,
        bool canViewMl,
        CancellationToken cancellationToken)
    {
        var activeRunId = await dbContext.ScoringRuns.AsNoTracking()
            .Where(run => run.Kind == kind && ScoringRunStatuses.Active.Contains(run.Status))
            .OrderByDescending(run => run.StartedAt)
            .Select(run => (Guid?)run.Id)
            .FirstOrDefaultAsync(cancellationToken);

        var lastCompletedRow = await dbContext.ScoringRuns.AsNoTracking()
            .Where(run => run.Kind == kind && run.Status == ScoringRunStatuses.Completed)
            .OrderByDescending(run => run.FinishedAt)
            .ThenByDescending(run => run.StartedAt)
            .Select(run => new { run.ModelVersion, run.StartedAt, run.FinishedAt, run.ContactsScored })
            .FirstOrDefaultAsync(cancellationToken);
        var lastCompleted = lastCompletedRow is null
            ? null
            : new ScoringRunSnapshot(
                lastCompletedRow.ModelVersion,
                lastCompletedRow.StartedAt,
                lastCompletedRow.FinishedAt,
                lastCompletedRow.ContactsScored);

        var lastFailedFinishedAt = await dbContext.ScoringRuns.AsNoTracking()
            .Where(run => run.Kind == kind && run.Status == ScoringRunStatuses.Failed)
            .OrderByDescending(run => run.FinishedAt)
            .Select(run => run.FinishedAt)
            .FirstOrDefaultAsync(cancellationToken);

        var lastRun = await dbContext.ScoringRuns.AsNoTracking()
            .Where(run => run.Kind == kind)
            .OrderByDescending(run => run.StartedAt)
            .ThenByDescending(run => run.CreatedAt)
            .Select(run => new { run.Id, run.Status })
            .FirstOrDefaultAsync(cancellationToken);

        var decision = ScoringFreshnessEvaluator.Evaluate(new ScoringFreshnessInput(
            mlEnabled,
            effectiveVersion,
            activeRunId,
            lastCompleted,
            lastFailedFinishedAt,
            ordersChangedAt,
            now,
            timeZoneId,
            schedule));

        return new ScoringKindStatusView(
            kind,
            decision.Freshness,
            canViewMl ? effectiveVersion : null,
            lastCompleted?.FinishedAt,
            canViewMl ? lastCompleted?.ModelVersion : null,
            canViewMl ? lastRun?.Status : null,
            canViewMl ? lastRun?.Id : null,
            canViewMl ? activeRunId : null,
            canViewMl ? lastCompleted?.ContactsScored : null,
            decision.OrdersChangedSinceLastRun);
    }
}
