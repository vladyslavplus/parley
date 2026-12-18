using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Parley.Campaigns.Features.Webhooks.Shared;
using Parley.Campaigns.Options;
using Parley.Campaigns.Persistence;
using Parley.SharedKernel.Results;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Campaigns.Features.Webhooks.Get;

public sealed class GetDeliveryWebhookConfigQueryHandler(
    CampaignsDbContext dbContext,
    ITenantContext tenantContext,
    IOptions<CampaignsDeliveryWebhookOptions> options) : IRequestHandler<GetDeliveryWebhookConfigQuery, Result<DeliveryWebhookConfigView>>
{
    public async ValueTask<Result<DeliveryWebhookConfigView>> Handle(
        GetDeliveryWebhookConfigQuery query,
        CancellationToken cancellationToken)
    {
        var organizationId = tenantContext.OrganizationId;
        var webhook = await dbContext.DeliveryWebhooks.AsNoTracking().FirstOrDefaultAsync(cancellationToken);
        return Result<DeliveryWebhookConfigView>.Success(DeliveryWebhookViews.ToConfigView(webhook, organizationId, options.Value));
    }
}
