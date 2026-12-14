using Microsoft.EntityFrameworkCore;
using Parley.Campaigns.Domain.Attribution;
using Parley.Campaigns.Domain.Campaigns;
using Parley.Campaigns.Domain.Lift;
using Parley.Campaigns.Persistence;
using Parley.Crm.Contracts.Events;
using Parley.SharedKernel.Outbox.Consumers;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Campaigns.Features.Campaigns.Attribution.Refresh;

/// <summary>
/// Requests an attribution run of each completed campaign that targeted the contact and whose attribution window contains the
/// event instant (<c>started_at &lt; ordered_at &lt;= started_at + window</c>, the window of the attribution runner). A cancellation
/// carries its own instant, the cancel time, so it reaches the campaigns whose window contains that time.
/// </summary>
public sealed class OrderRecordedAttributionConsumer(CampaignsDbContext dbContext, ITenantContext tenantContext)
    : IIntegrationEventConsumer<OrderRecorded>
{
    public async Task ConsumeAsync(OrderRecorded integrationEvent, CancellationToken cancellationToken)
    {
        var orderedAt = integrationEvent.OrderedAt.UtcDateTime;
        var candidates = await dbContext.Campaigns.AsNoTracking()
            .Where(campaign => campaign.Status == CampaignStatuses.Completed
                && campaign.StartedAt != null
                && campaign.StartedAt < orderedAt
                && dbContext.Recipients.Any(recipient => recipient.CampaignId == campaign.Id
                    && recipient.ContactId == integrationEvent.ContactId
                    && recipient.IsTargeted))
            .Select(campaign => new { campaign.Id, campaign.StartedAt, campaign.AttributionWindowDays })
            .ToListAsync(cancellationToken);

        var inWindow = candidates
            .Where(row => orderedAt <= row.StartedAt!.Value.AddDays(row.AttributionWindowDays))
            .ToList();

        // A campaign whose stored figures are final keeps them, so a backdated order does not rewrite final figures.
        var finalIds = await FinalCampaignIdsAsync(inWindow.Select(row => row.Id).ToList(), cancellationToken);
        foreach (var campaign in inWindow.Where(row => !finalIds.Contains(row.Id)))
        {
            await RequestAsync(campaign.Id, integrationEvent.OccurredAt.UtcDateTime, cancellationToken);
        }
    }

    private async Task<HashSet<Guid>> FinalCampaignIdsAsync(IReadOnlyCollection<Guid> campaignIds, CancellationToken cancellationToken)
    {
        if (campaignIds.Count == 0)
        {
            return [];
        }

        var results = await dbContext.CampaignResults.AsNoTracking()
            .Where(result => campaignIds.Contains(result.CampaignId))
            .Select(result => new { result.CampaignId, result.WindowEndsAt, result.ComputedAt })
            .ToListAsync(cancellationToken);
        return results
            .Where(result => ResultStatus.IsFinal(result.WindowEndsAt, result.ComputedAt))
            .Select(result => result.CampaignId)
            .ToHashSet();
    }

    private async Task RequestAsync(Guid campaignId, DateTime requestedAt, CancellationToken cancellationToken)
    {
        var request = await dbContext.AttributionRefreshRequests
            .FirstOrDefaultAsync(row => row.CampaignId == campaignId, cancellationToken);
        if (request is null)
        {
            dbContext.AttributionRefreshRequests.Add(new AttributionRefreshRequest
            {
                CampaignId = campaignId,
                OrganizationId = tenantContext.OrganizationId,
                RequestedAt = requestedAt,
            });
            return;
        }

        request.RequestedAt = request.RequestedAt >= requestedAt ? request.RequestedAt : requestedAt;
    }
}
