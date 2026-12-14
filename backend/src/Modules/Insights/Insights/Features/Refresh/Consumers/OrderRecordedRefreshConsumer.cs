using Microsoft.EntityFrameworkCore;
using Parley.Crm.Contracts.Events;
using Parley.Insights.Domain.Refresh;
using Parley.Insights.Persistence;
using Parley.SharedKernel.Outbox.Consumers;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Insights.Features.Refresh.Consumers;

/// <summary>
/// Requests a refresh of the organization's RFM snapshot and priority list when an order is recorded or cancelled. The request
/// row only moves forward, so a replayed event and a burst of events leave one pending refresh.
/// </summary>
public sealed class OrderRecordedRefreshConsumer(InsightsDbContext dbContext, ITenantContext tenantContext)
    : IIntegrationEventConsumer<OrderRecorded>
{
    public async Task ConsumeAsync(OrderRecorded integrationEvent, CancellationToken cancellationToken)
    {
        var organizationId = tenantContext.OrganizationId;
        var occurredAt = integrationEvent.OccurredAt.UtcDateTime;
        var request = await dbContext.DataRefreshRequests
            .FirstOrDefaultAsync(row => row.OrganizationId == organizationId, cancellationToken);
        if (request is null)
        {
            dbContext.DataRefreshRequests.Add(new DataRefreshRequest
            {
                OrganizationId = organizationId,
                RequestedAt = occurredAt,
            });
            return;
        }

        request.RequestedAt = request.RequestedAt >= occurredAt ? request.RequestedAt : occurredAt;
    }
}
