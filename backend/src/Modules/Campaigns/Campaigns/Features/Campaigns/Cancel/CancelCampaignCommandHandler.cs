using Mediator;
using Microsoft.EntityFrameworkCore;
using Parley.Campaigns.Contracts.Audit;
using Parley.Campaigns.Contracts.Errors;
using Parley.Campaigns.Domain.Campaigns;
using Parley.Campaigns.Features.Campaigns.Shared;
using Parley.Campaigns.Persistence;
using Parley.SharedKernel.Outbox.Audit;
using Parley.SharedKernel.Outbox.Publishing;
using Parley.SharedKernel.Results;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Campaigns.Features.Campaigns.Cancel;

public sealed class CancelCampaignCommandHandler(
    CampaignsDbContext dbContext,
    ITenantContext tenantContext,
    ICurrentUser currentUser,
    IModuleOutbox<CampaignsDbContext> outbox,
    TimeProvider timeProvider) : IRequestHandler<CancelCampaignCommand, Result<CampaignView>>
{
    public async ValueTask<Result<CampaignView>> Handle(CancelCampaignCommand command, CancellationToken cancellationToken)
    {
        var status = await dbContext.Campaigns
            .AsNoTracking()
            .Where(campaign => campaign.Id == command.Id)
            .Select(campaign => campaign.Status)
            .FirstOrDefaultAsync(cancellationToken);
        if (status is null)
        {
            return Result<CampaignView>.Failure(Error.NotFound(CampaignsErrorCodes.CampaignNotFound));
        }

        if (status is not (CampaignStatuses.Draft or CampaignStatuses.Ready))
        {
            return Result<CampaignView>.Failure(Error.Conflict(CampaignsErrorCodes.CampaignInvalidState));
        }

        var now = timeProvider.GetUtcNow();
        var userId = currentUser.RequireUserId();
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        // The status is the guard: a concurrent transition that already moved the campaign updates no row here.
        var updated = await dbContext.Campaigns
            .Where(campaign => campaign.Id == command.Id
                && (campaign.Status == CampaignStatuses.Draft || campaign.Status == CampaignStatuses.Ready))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(campaign => campaign.Status, CampaignStatuses.Cancelled)
                .SetProperty(campaign => campaign.ScheduledAt, (DateTime?)null)
                .SetProperty(campaign => campaign.ScheduledBy, (Guid?)null)
                .SetProperty(campaign => campaign.UpdatedAt, now.UtcDateTime), cancellationToken);
        if (updated == 0)
        {
            return Result<CampaignView>.Failure(Error.Conflict(CampaignsErrorCodes.CampaignInvalidState));
        }

        outbox.AddAuditRecorded(
            userId,
            tenantContext.OrganizationId,
            CampaignsAuditActions.CampaignCancelled,
            timeProvider,
            CampaignsAuditTargetTypes.Campaign,
            command.Id);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var view = await CampaignLookup.FindViewAsync(dbContext, command.Id, cancellationToken);
        return view is null
            ? Result<CampaignView>.Failure(Error.NotFound(CampaignsErrorCodes.CampaignNotFound))
            : Result<CampaignView>.Success(view);
    }
}
