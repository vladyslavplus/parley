using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Parley.Campaigns.Contracts.Audit;
using Parley.Campaigns.Contracts.Errors;
using Parley.Campaigns.Domain.Campaigns;
using Parley.Campaigns.Features.Campaigns.Shared;
using Parley.Campaigns.Options;
using Parley.Campaigns.Persistence;
using Parley.SharedKernel.Outbox.Audit;
using Parley.SharedKernel.Outbox.Publishing;
using Parley.SharedKernel.Results;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Campaigns.Features.Campaigns.Schedule;

public sealed class ScheduleCampaignCommandHandler(
    CampaignsDbContext dbContext,
    ITenantContext tenantContext,
    ICurrentUser currentUser,
    IModuleOutbox<CampaignsDbContext> outbox,
    IOptions<CampaignsScheduleOptions> scheduleOptions,
    TimeProvider timeProvider) : IRequestHandler<ScheduleCampaignCommand, Result<CampaignView>>
{
    public async ValueTask<Result<CampaignView>> Handle(ScheduleCampaignCommand command, CancellationToken cancellationToken)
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

        if (status != CampaignStatuses.Ready)
        {
            return Result<CampaignView>.Failure(Error.Conflict(CampaignsErrorCodes.CampaignInvalidState));
        }

        var now = timeProvider.GetUtcNow();
        var nowUtc = now.UtcDateTime;
        var scheduledUtc = command.ScheduledAt?.UtcDateTime;
        if (scheduledUtc is { } instant)
        {
            if (instant <= nowUtc)
            {
                return Result<CampaignView>.Failure(Error.Validation(CampaignsErrorCodes.CampaignScheduledAtInPast));
            }

            if (instant > nowUtc.Add(scheduleOptions.Value.MaxLeadTime))
            {
                return Result<CampaignView>.Failure(Error.Validation(CampaignsErrorCodes.CampaignScheduledAtTooFar));
            }
        }

        var userId = currentUser.RequireUserId();
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        // The status is the guard: a concurrent start or cancel that already moved the campaign updates no row here.
        var updated = await dbContext.Campaigns
            .Where(campaign => campaign.Id == command.Id && campaign.Status == CampaignStatuses.Ready)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(campaign => campaign.ScheduledAt, scheduledUtc)
                .SetProperty(campaign => campaign.ScheduledBy, scheduledUtc is null ? (Guid?)null : userId)
                .SetProperty(campaign => campaign.UpdatedAt, nowUtc), cancellationToken);
        if (updated == 0)
        {
            return Result<CampaignView>.Failure(Error.Conflict(CampaignsErrorCodes.CampaignInvalidState));
        }

        outbox.AddAuditRecorded(
            userId,
            tenantContext.OrganizationId,
            CampaignsAuditActions.CampaignScheduled,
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
