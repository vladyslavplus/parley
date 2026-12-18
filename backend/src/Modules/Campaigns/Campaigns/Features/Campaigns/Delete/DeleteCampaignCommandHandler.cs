using Mediator;
using Microsoft.EntityFrameworkCore;
using Parley.Campaigns.Contracts.Audit;
using Parley.Campaigns.Contracts.Errors;
using Parley.Campaigns.Domain.Campaigns;
using Parley.Campaigns.Persistence;
using Parley.SharedKernel.Outbox.Audit;
using Parley.SharedKernel.Outbox.Publishing;
using Parley.SharedKernel.Results;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Campaigns.Features.Campaigns.Delete;

public sealed class DeleteCampaignCommandHandler(
    CampaignsDbContext dbContext,
    ITenantContext tenantContext,
    ICurrentUser currentUser,
    IModuleOutbox<CampaignsDbContext> outbox,
    TimeProvider timeProvider) : IRequestHandler<DeleteCampaignCommand, Result>
{
    public async ValueTask<Result> Handle(DeleteCampaignCommand command, CancellationToken cancellationToken)
    {
        var campaign = await dbContext.Campaigns
            .AsNoTracking()
            .Where(row => row.Id == command.Id)
            .Select(row => new { row.Status, row.AudienceFrozenAt })
            .FirstOrDefaultAsync(cancellationToken);
        if (campaign is null)
        {
            return Result.Failure(Error.NotFound(CampaignsErrorCodes.CampaignNotFound));
        }

        if (campaign.Status != CampaignStatuses.Draft || campaign.AudienceFrozenAt is not null)
        {
            return Result.Failure(Error.Conflict(CampaignsErrorCodes.CampaignNotDraft));
        }

        var userId = currentUser.RequireUserId();
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        // The row predicate repeats the guard, so a concurrent freeze or state change deletes nothing.
        var deleted = await dbContext.Campaigns
            .Where(row => row.Id == command.Id && row.Status == CampaignStatuses.Draft && row.AudienceFrozenAt == null)
            .ExecuteDeleteAsync(cancellationToken);
        if (deleted == 0)
        {
            return Result.Failure(Error.Conflict(CampaignsErrorCodes.CampaignNotDraft));
        }

        outbox.AddAuditRecorded(
            userId,
            tenantContext.OrganizationId,
            CampaignsAuditActions.CampaignDeleted,
            timeProvider,
            CampaignsAuditTargetTypes.Campaign,
            command.Id);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }
}
