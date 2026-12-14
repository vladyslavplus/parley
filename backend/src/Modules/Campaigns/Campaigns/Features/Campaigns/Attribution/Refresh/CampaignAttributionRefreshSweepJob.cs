using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Parley.Campaigns.Options;
using Parley.Campaigns.Persistence;
using Parley.SharedKernel.BackgroundJobs;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Campaigns.Features.Campaigns.Attribution.Refresh;

/// <summary>
/// Five-minute platform-wide sweep: queues one attribution refresh for each campaign whose order changes are older than the
/// debounce and not yet processed. The sweep only enqueues. The refresh job stamps the request processed after its run, so a
/// run that fails leaves the request pending for the next sweep.
/// </summary>
public sealed class CampaignAttributionRefreshSweepJob(
    IMutableTenantContext tenantContext,
    CampaignsDbContext dbContext,
    CampaignAttributionScheduler scheduler,
    IOptions<CampaignsAttributionOptions> options,
    TimeProvider timeProvider) : TenantBackgroundJob(tenantContext)
{
    protected override bool PlatformWide => true;

    protected override async Task RunAsync(CancellationToken cancellationToken)
    {
        var quietSince = timeProvider.GetUtcNow().UtcDateTime - options.Value.RefreshDebounce;
        var due = await dbContext.AttributionRefreshRequests.IgnoreQueryFilters()
            .Where(request => request.RequestedAt <= quietSince
                && (request.ProcessedAt == null || request.ProcessedAt < request.RequestedAt))
            .Select(request => new { request.OrganizationId, request.CampaignId })
            .ToListAsync(cancellationToken);

        foreach (var request in due)
        {
            scheduler.ScheduleRefresh(request.OrganizationId, request.CampaignId);
        }
    }
}
