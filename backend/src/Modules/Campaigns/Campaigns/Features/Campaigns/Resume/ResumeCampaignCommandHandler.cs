using Mediator;
using Microsoft.EntityFrameworkCore;
using Parley.Campaigns.Contracts.Audit;
using Parley.Campaigns.Contracts.Errors;
using Parley.Campaigns.Domain.Campaigns;
using Parley.Campaigns.Features.Campaigns.Shared;
using Parley.Campaigns.Features.Campaigns.Start;
using Parley.Campaigns.Persistence;
using Parley.SharedKernel.Outbox.Audit;
using Parley.SharedKernel.Outbox.Publishing;
using Parley.SharedKernel.Results;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Campaigns.Features.Campaigns.Resume;

public sealed class ResumeCampaignCommandHandler(
    CampaignsDbContext dbContext,
    ITenantContext tenantContext,
    ICurrentUser currentUser,
    IModuleOutbox<CampaignsDbContext> outbox,
    CampaignSendScheduler scheduler,
    TimeProvider timeProvider) : IRequestHandler<ResumeCampaignCommand, Result<CampaignView>>
{
    public async ValueTask<Result<CampaignView>> Handle(ResumeCampaignCommand command, CancellationToken cancellationToken)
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

        if (status != CampaignStatuses.Paused)
        {
            return Result<CampaignView>.Failure(Error.Conflict(CampaignsErrorCodes.CampaignInvalidState));
        }

        var now = timeProvider.GetUtcNow();
        var userId = currentUser.RequireUserId();
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        // StartedAt and StartedBy stay untouched: the experiment window started with the first send and keeps running.
        var updated = await dbContext.Campaigns
            .Where(campaign => campaign.Id == command.Id && campaign.Status == CampaignStatuses.Paused)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(campaign => campaign.Status, CampaignStatuses.Sending)
                .SetProperty(campaign => campaign.PausedAt, (DateTime?)null)
                .SetProperty(campaign => campaign.UpdatedAt, now.UtcDateTime), cancellationToken);
        if (updated == 0)
        {
            return Result<CampaignView>.Failure(Error.Conflict(CampaignsErrorCodes.CampaignInvalidState));
        }

        outbox.AddAuditRecorded(
            userId,
            tenantContext.OrganizationId,
            CampaignsAuditActions.CampaignResumed,
            timeProvider,
            CampaignsAuditTargetTypes.Campaign,
            command.Id);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        // Queued after the commit, so the job always finds a sending campaign.
        scheduler.Schedule(tenantContext.OrganizationId, command.Id);

        var view = await CampaignLookup.FindViewAsync(dbContext, command.Id, cancellationToken);
        return view is null
            ? Result<CampaignView>.Failure(Error.NotFound(CampaignsErrorCodes.CampaignNotFound))
            : Result<CampaignView>.Success(view);
    }
}
