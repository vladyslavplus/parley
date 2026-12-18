using Microsoft.EntityFrameworkCore;
using Parley.Campaigns.Contracts.Audit;
using Parley.Campaigns.Domain.Campaigns;
using Parley.Campaigns.Features.Campaigns.Start;
using Parley.Campaigns.Persistence;
using Parley.SharedKernel.Outbox.Audit;
using Parley.SharedKernel.Outbox.Publishing;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Campaigns.Features.Campaigns.Schedule;

/// <summary>
/// Starts one scheduled campaign when its planned send instant is due. The transition is atomic on the ready state and the
/// due instant, so two sweeps that pick up the same campaign start it once; only the winner writes the audit event and
/// queues the send job.
/// </summary>
public sealed class CampaignScheduledStarter(
    CampaignsDbContext dbContext,
    ITenantContext tenantContext,
    IModuleOutbox<CampaignsDbContext> outbox,
    CampaignSendScheduler sendScheduler,
    TimeProvider timeProvider)
{
    public async Task StartDueAsync(Guid campaignId, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var nowUtc = now.UtcDateTime;
        var scheduledBy = await dbContext.Campaigns
            .AsNoTracking()
            .Where(campaign => campaign.Id == campaignId)
            .Select(campaign => campaign.ScheduledBy)
            .FirstOrDefaultAsync(cancellationToken);

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var updated = await dbContext.Campaigns
            .Where(campaign => campaign.Id == campaignId
                && campaign.Status == CampaignStatuses.Ready
                && campaign.ScheduledAt != null
                && campaign.ScheduledAt <= nowUtc)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(campaign => campaign.Status, CampaignStatuses.Sending)
                .SetProperty(campaign => campaign.StartedAt, nowUtc)
                .SetProperty(campaign => campaign.StartedBy, scheduledBy)
                .SetProperty(campaign => campaign.ScheduledAt, (DateTime?)null)
                .SetProperty(campaign => campaign.ScheduledBy, (Guid?)null)
                .SetProperty(campaign => campaign.UpdatedAt, nowUtc), cancellationToken);
        if (updated == 0)
        {
            await transaction.CommitAsync(cancellationToken);
            return;
        }

        outbox.AddAuditRecorded(
            scheduledBy,
            tenantContext.OrganizationId,
            CampaignsAuditActions.CampaignStarted,
            timeProvider,
            CampaignsAuditTargetTypes.Campaign,
            campaignId);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        // Queued after the commit, so the job always finds a sending campaign.
        sendScheduler.Schedule(tenantContext.OrganizationId, campaignId);
    }
}
