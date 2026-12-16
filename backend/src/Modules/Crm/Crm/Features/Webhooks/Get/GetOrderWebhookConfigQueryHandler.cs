using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Parley.Crm.Features.Webhooks.Shared;
using Parley.Crm.Options;
using Parley.Crm.Persistence;
using Parley.SharedKernel.Results;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Crm.Features.Webhooks.Get;

public sealed class GetOrderWebhookConfigQueryHandler(
    CrmDbContext dbContext,
    ITenantContext tenantContext,
    IOptions<CrmOrderWebhookOptions> options) : IRequestHandler<GetOrderWebhookConfigQuery, Result<OrderWebhookConfigView>>
{
    public async ValueTask<Result<OrderWebhookConfigView>> Handle(GetOrderWebhookConfigQuery query, CancellationToken cancellationToken)
    {
        var organizationId = tenantContext.OrganizationId;
        var webhook = await dbContext.OrderWebhooks.AsNoTracking().FirstOrDefaultAsync(cancellationToken);
        return Result<OrderWebhookConfigView>.Success(OrderWebhookViews.ToConfigView(webhook, organizationId, options.Value));
    }
}
