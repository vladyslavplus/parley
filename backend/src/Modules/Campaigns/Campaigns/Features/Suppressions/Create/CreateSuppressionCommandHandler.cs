using Mediator;
using Microsoft.EntityFrameworkCore;
using Parley.Campaigns.Contracts.Audit;
using Parley.Campaigns.Contracts.Errors;
using Parley.Campaigns.Domain.Suppressions;
using Parley.Campaigns.Features.Suppressions.Shared;
using Parley.Campaigns.Persistence;
using Parley.Crm.Contracts.Recipients;
using Parley.SharedKernel.Outbox.Audit;
using Parley.SharedKernel.Outbox.Publishing;
using Parley.SharedKernel.Persistence.Concurrency;
using Parley.SharedKernel.Results;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Campaigns.Features.Suppressions.Create;

public sealed class CreateSuppressionCommandHandler(
    CampaignsDbContext dbContext,
    ITenantContext tenantContext,
    ICurrentUser currentUser,
    ICrmContactEmailLookup contactLookup,
    IModuleOutbox<CampaignsDbContext> outbox,
    TimeProvider timeProvider) : IRequestHandler<CreateSuppressionCommand, Result<SuppressionView>>
{
    public async ValueTask<Result<SuppressionView>> Handle(CreateSuppressionCommand command, CancellationToken cancellationToken)
    {
        if (!SuppressionAddresses.IsValid(command.Email))
        {
            return Result<SuppressionView>.Failure(Error.Validation(CampaignsErrorCodes.SuppressionEmailInvalid));
        }

        var normalized = SuppressionAddresses.Normalize(command.Email)!;
        if (await dbContext.Suppressions
            .AsNoTracking()
            .AnyAsync(suppression => suppression.EmailNormalized == normalized, cancellationToken))
        {
            return Result<SuppressionView>.Failure(Error.Conflict(CampaignsErrorCodes.SuppressionAlreadyExists));
        }

        var contactId = await contactLookup.FindContactIdByNormalizedEmailAsync(normalized, cancellationToken);
        var now = timeProvider.GetUtcNow();
        var suppression = new Suppression
        {
            OrganizationId = tenantContext.OrganizationId,
            ContactId = contactId,
            EmailNormalized = normalized,
            Reason = SuppressionReasons.Manual,
            SuppressedAt = now.UtcDateTime,
        };
        dbContext.Suppressions.Add(suppression);
        outbox.AddAuditRecorded(
            currentUser.RequireUserId(),
            tenantContext.OrganizationId,
            CampaignsAuditActions.SuppressionAdded,
            timeProvider,
            CampaignsAuditTargetTypes.Suppression,
            suppression.Id);

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (UniqueConstraintViolations.IsViolationOf(exception, CampaignsSchemaNames.SuppressionEmailIndex))
        {
            return Result<SuppressionView>.Failure(Error.Conflict(CampaignsErrorCodes.SuppressionAlreadyExists));
        }

        return Result<SuppressionView>.Success(new SuppressionView(
            suppression.Id,
            suppression.ContactId,
            suppression.EmailNormalized,
            suppression.Reason,
            suppression.SuppressedAt));
    }
}
