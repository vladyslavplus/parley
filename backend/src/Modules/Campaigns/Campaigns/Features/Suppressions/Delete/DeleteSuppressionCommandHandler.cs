using Mediator;
using Microsoft.EntityFrameworkCore;
using Parley.Campaigns.Contracts.Audit;
using Parley.Campaigns.Contracts.Errors;
using Parley.Campaigns.Domain.Suppressions;
using Parley.Campaigns.Persistence;
using Parley.SharedKernel.Outbox.Audit;
using Parley.SharedKernel.Outbox.Publishing;
using Parley.SharedKernel.Results;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Campaigns.Features.Suppressions.Delete;

public sealed class DeleteSuppressionCommandHandler(
    CampaignsDbContext dbContext,
    ITenantContext tenantContext,
    ICurrentUser currentUser,
    IModuleOutbox<CampaignsDbContext> outbox,
    TimeProvider timeProvider) : IRequestHandler<DeleteSuppressionCommand, Result>
{
    public async ValueTask<Result> Handle(DeleteSuppressionCommand command, CancellationToken cancellationToken)
    {
        var failure = await FindRemovalFailureAsync(command.Id, cancellationToken);
        if (failure is not null)
        {
            return failure;
        }

        var userId = currentUser.RequireUserId();
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        // The tenant query filter scopes the delete: another organization's suppression deletes no row.
        // The reason predicate keeps unsubscribed and complaint rows even if a concurrent change happened after the read.
        var deleted = await dbContext.Suppressions
            .Where(suppression => suppression.Id == command.Id
                && (suppression.Reason == SuppressionReasons.Manual || suppression.Reason == SuppressionReasons.HardBounce))
            .ExecuteDeleteAsync(cancellationToken);
        if (deleted == 0)
        {
            return await FindRemovalFailureAsync(command.Id, cancellationToken)
                ?? Result.Failure(Error.NotFound(CampaignsErrorCodes.SuppressionNotFound));
        }

        outbox.AddAuditRecorded(
            userId,
            tenantContext.OrganizationId,
            CampaignsAuditActions.SuppressionRemoved,
            timeProvider,
            CampaignsAuditTargetTypes.Suppression,
            command.Id);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }

    private async Task<Result?> FindRemovalFailureAsync(Guid id, CancellationToken cancellationToken)
    {
        var reason = await dbContext.Suppressions
            .AsNoTracking()
            .Where(suppression => suppression.Id == id)
            .Select(suppression => suppression.Reason)
            .SingleOrDefaultAsync(cancellationToken);
        if (reason is null)
        {
            return Result.Failure(Error.NotFound(CampaignsErrorCodes.SuppressionNotFound));
        }

        return SuppressionReasons.IsRemovable(reason)
            ? null
            : Result.Failure(Error.Conflict(CampaignsErrorCodes.SuppressionNotRemovable));
    }
}
