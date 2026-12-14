using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Parley.Insights.Options;
using Parley.Insights.Persistence;
using Parley.SharedKernel.BackgroundJobs;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Insights.Features.Refresh;

/// <summary>
/// Five-minute platform-wide sweep: queues one refresh for each organization whose order changes are older than the debounce
/// and not yet processed. A refresh still running is queued again by the next sweep; the day lock makes that run leave at once.
/// </summary>
public sealed class InsightsDataRefreshSweepJob(
    IMutableTenantContext tenantContext,
    InsightsDbContext dbContext,
    InsightsDataRefreshScheduler scheduler,
    IOptions<InsightsRefreshOptions> options,
    TimeProvider timeProvider) : TenantBackgroundJob(tenantContext)
{
    protected override bool PlatformWide => true;

    protected override async Task RunAsync(CancellationToken cancellationToken)
    {
        var quietSince = timeProvider.GetUtcNow().UtcDateTime - options.Value.Debounce;
        var due = await dbContext.DataRefreshRequests.IgnoreQueryFilters()
            .Where(request => request.RequestedAt <= quietSince
                && (request.ProcessedAt == null || request.ProcessedAt < request.RequestedAt))
            .Select(request => request.OrganizationId)
            .ToListAsync(cancellationToken);

        foreach (var organizationId in due)
        {
            scheduler.Schedule(organizationId);
        }
    }
}
