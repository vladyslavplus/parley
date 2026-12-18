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

namespace Parley.Campaigns.Features.Campaigns.Pause;

public sealed class PauseCampaignCommandHandler(
    CampaignsDbContext dbContext,
    ITenantContext tenantContext,
    ICurrentUser currentUser,
    IModuleOutbox<CampaignsDbContext> outbox,
    TimeProvider timeProvider) : IRequestHandler<PauseCampaignCommand, Result<CampaignView>>
{
    public async ValueTask<Result<CampaignView>> Handle(PauseCampaignCommand command, CancellationToken cancellationToken)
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

        if (status != CampaignStatuses.Sending)
        {
            return Result<CampaignView>.Failure(Error.Conflict(CampaignsErrorCodes.CampaignInvalidState));
        }

        var now = timeProvider.GetUtcNow();
        var userId = currentUser.RequireUserId();
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        // The status is the guard: a concurrent pause or completion that already moved the campaign updates no row here.
        var updated = await dbContext.Campaigns
            .Where(campaign => campaign.Id == command.Id && campaign.Status == CampaignStatuses.Sending)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(campaign => campaign.Status, CampaignStatuses.Paused)
                .SetProperty(campaign => campaign.PausedAt, now.UtcDateTime)
                .SetProperty(campaign => campaign.UpdatedAt, now.UtcDateTime), cancellationToken);
        if (updated == 0)
        {
            return Result<CampaignView>.Failure(Error.Conflict(CampaignsErrorCodes.CampaignInvalidState));
        }

        outbox.AddAuditRecorded(
            userId,
            tenantContext.OrganizationId,
            CampaignsAuditActions.CampaignPaused,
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
