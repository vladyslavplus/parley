using Microsoft.EntityFrameworkCore;
using Parley.Campaigns.Persistence;
using Parley.SharedKernel.BackgroundJobs;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Campaigns.Features.Campaigns.Attribution.Refresh;

/// <summary>
/// Runs the attribution of one campaign for a pending refresh request. The request instant is read at the start; the request is
/// stamped processed with that instant only after the run succeeds, so an order that arrives during the run stays pending. A
/// request already processed is skipped, so a duplicate queued job does no second run. A failed run stamps nothing: Hangfire
/// retries it, and the next sweep queues it again if the retries run out.
/// </summary>
public sealed class CampaignAttributionRefreshJob(
    IMutableTenantContext tenantContext,
    CampaignsDbContext dbContext,
    CampaignAttributionRunner runner) : TenantBackgroundJob(tenantContext)
{
    private Guid _campaignId;

    /// <summary>Entry point enqueued by the sweep.</summary>
    public Task ExecuteAsync(Guid organizationId, Guid campaignId, CancellationToken cancellationToken)
    {
        _campaignId = campaignId;
        return ExecuteAsync(organizationId, cancellationToken);
    }

    protected override async Task RunAsync(CancellationToken cancellationToken)
    {
        var request = await dbContext.AttributionRefreshRequests.AsNoTracking()
            .Where(row => row.CampaignId == _campaignId)
            .Select(row => new { row.RequestedAt, row.ProcessedAt })
            .FirstOrDefaultAsync(cancellationToken);
        if (request is null || request.ProcessedAt is not null && request.ProcessedAt >= request.RequestedAt)
        {
            return;
        }

        await runner.RunAsync(_campaignId, cancellationToken);

        await dbContext.AttributionRefreshRequests
            .Where(row => row.CampaignId == _campaignId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.ProcessedAt, request.RequestedAt), cancellationToken);
    }
}
