using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Parley.Identity.Contracts.Organizations;
using Parley.Insights.Features.Daily;
using Parley.Insights.Features.Priority.Build;
using Parley.Insights.Features.Rfm.Compute;
using Parley.Insights.Persistence;
using Parley.SharedKernel.BackgroundJobs;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Insights.Features.Refresh;

/// <summary>
/// Recomputes today's RFM snapshot and then the priority list after the organization's orders changed. A request that is
/// already processed ends at once, so a duplicate queued job does no second recompute. The job takes the day lock, so it never
/// interleaves with the daily run; when the lock is held, it leaves and the next sweep queues it again. The request instant is
/// read at the start and stored as processed only after both steps, so a change made while the job runs stays pending.
/// </summary>
public sealed class InsightsDataRefreshJob(
    IMutableTenantContext tenantContext,
    ITenantContext currentTenant,
    RfmSnapshotRunner rfm,
    PriorityBuildRunner priority,
    InsightsDbContext dbContext,
    InsightsDailyLock locks,
    IOrganizationDirectory organizations,
    TimeProvider timeProvider,
    ILogger<InsightsDataRefreshJob> logger) : TenantBackgroundJob(tenantContext)
{
    protected override async Task RunAsync(CancellationToken cancellationToken)
    {
        var organizationId = currentTenant.OrganizationId;
        var request = await dbContext.DataRefreshRequests.AsNoTracking()
            .Where(row => row.OrganizationId == organizationId)
            .Select(row => new { row.RequestedAt, row.ProcessedAt })
            .FirstOrDefaultAsync(cancellationToken);
        if (request is null || request.ProcessedAt is not null && request.ProcessedAt >= request.RequestedAt)
        {
            return;
        }

        var asOf = await OrganizationDays.TodayAsync(organizations, timeProvider, organizationId, cancellationToken);
        await using var lease = await locks.TryAcquireAsync(organizationId, asOf, cancellationToken);
        if (lease is null)
        {
            logger.LogInformation("The insights run of day {AsOf} is in progress for this organization; the refresh left for the next sweep.", asOf);
            return;
        }

        await rfm.RunAsync(asOf, cancellationToken);
        await priority.RunAsync(asOf, cancellationToken);

        await dbContext.DataRefreshRequests
            .Where(row => row.OrganizationId == organizationId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.ProcessedAt, request.RequestedAt), cancellationToken);
    }
}
