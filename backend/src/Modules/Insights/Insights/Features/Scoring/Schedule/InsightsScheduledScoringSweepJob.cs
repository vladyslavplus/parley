using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Parley.Identity.Contracts.Organizations;
using Parley.Insights.Contracts.Scores;
using Parley.Insights.Domain.Calendar;
using Parley.Insights.Domain.Ml;
using Parley.Insights.Features.Scoring.Run;
using Parley.Insights.Features.Scoring.Shared;
using Parley.Insights.Options;
using Parley.Insights.Persistence;
using Parley.SharedKernel.BackgroundJobs;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Insights.Features.Scoring.Schedule;

/// <summary>
/// Fifteen-minute platform-wide sweep that queues scoring runs for organizations whose scores are due: never scored, active
/// model changed, orders changed past the debounce, or a new local day past the configured hour. Per-kind cooldown, an
/// active run or a disabled schedule skip the organization; a racing start that hits the partial unique index is ignored.
/// </summary>
public sealed class InsightsScheduledScoringSweepJob(
    IMutableTenantContext tenantContext,
    IOrganizationDirectory organizations,
    InsightsDbContext dbContext,
    ScoringRunScheduler scheduler,
    IOptions<InsightsScoringScheduleOptions> scheduleOptions,
    TimeProvider timeProvider,
    ILogger<InsightsScheduledScoringSweepJob> logger) : TenantBackgroundJob(tenantContext)
{
    private static readonly IReadOnlyList<string> Kinds = [ScoreKinds.Uplift, ScoreKinds.Clv];

    protected override bool PlatformWide => true;

    protected override async Task RunAsync(CancellationToken cancellationToken)
    {
        var schedule = scheduleOptions.Value;
        if (!schedule.Enabled)
        {
            return;
        }

        var now = timeProvider.GetUtcNow();
        foreach (var organization in await organizations.ListAsync(cancellationToken))
        {
            if (!OrganizationCalendar.IsKnownZone(organization.TimeZone))
            {
                logger.LogWarning("Scheduled scoring skipped organization {OrganizationId}: its time zone is not known to the host.", organization.OrganizationId);
                continue;
            }

            TenantContext.Set(organization.OrganizationId);
            try
            {
                await EvaluateOrganizationAsync(organization, now, schedule, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "Scheduled scoring sweep failed for organization {OrganizationId}.", organization.OrganizationId);
            }
            finally
            {
                TenantContext.Clear();
                dbContext.ChangeTracker.Clear();
            }
        }
    }

    private async Task EvaluateOrganizationAsync(
        OrganizationTimeZone organization,
        DateTimeOffset now,
        InsightsScoringScheduleOptions schedule,
        CancellationToken cancellationToken)
    {
        var setting = await dbContext.MlSettings.AsNoTracking()
            .Select(row => new { row.MlEnabled, row.ActiveUpliftVersion, row.ActiveClvVersion })
            .FirstOrDefaultAsync(cancellationToken);
        if (setting is not { MlEnabled: true })
        {
            return;
        }

        var ordersChangedAt = await dbContext.DataRefreshRequests.AsNoTracking()
            .Where(row => row.OrganizationId == organization.OrganizationId)
            .Select(row => (DateTime?)row.RequestedAt)
            .FirstOrDefaultAsync(cancellationToken);

        foreach (var kind in Kinds)
        {
            var configuredVersion = kind == ScoreKinds.Uplift ? setting.ActiveUpliftVersion : setting.ActiveClvVersion;
            var model = await ActiveModelResolver.FindAsync(
                dbContext,
                organization.OrganizationId,
                kind,
                configuredVersion,
                cancellationToken);
            if (model is null)
            {
                continue;
            }

            var activeRunId = await dbContext.ScoringRuns.AsNoTracking()
                .Where(run => run.Kind == kind && ScoringRunStatuses.Active.Contains(run.Status))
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

            var decision = ScoringFreshnessEvaluator.Evaluate(new ScoringFreshnessInput(
                setting.MlEnabled,
                model.Version,
                activeRunId,
                lastCompleted,
                lastFailedFinishedAt,
                ordersChangedAt,
                now,
                organization.TimeZone,
                schedule));
            if (!decision.IsDueForScheduledRun)
            {
                continue;
            }

            var run = new ScoringRun
            {
                OrganizationId = organization.OrganizationId,
                Kind = kind,
                ModelName = model.ModelName,
                ModelVersion = model.Version,
                FeatureSchemaVersion = model.FeatureSchemaVersion,
                Status = ScoringRunStatuses.Queued,
                StartedBy = null,
                StartedAt = now.UtcDateTime,
            };
            dbContext.ScoringRuns.Add(run);
            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // Another start of this kind raced the sweep: the partial unique index keeps one active run, and this one is a no-op.
                dbContext.ChangeTracker.Clear();
                continue;
            }

            scheduler.Schedule(organization.OrganizationId, run.Id);
        }
    }
}
