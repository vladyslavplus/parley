using Mediator;
using Microsoft.EntityFrameworkCore;
using Parley.Crm.Contracts.Errors;
using Parley.Crm.Features.SavedViews.Shared;
using Parley.Crm.Persistence;
using Parley.Identity.Contracts.Authorization;
using Parley.Identity.Contracts.Errors;
using Parley.SharedKernel.Results;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Crm.Features.SavedViews.Delete;

public sealed class DeleteSavedViewCommandHandler(
    CrmDbContext dbContext,
    ICurrentUser currentUser,
    ITenantContext tenantContext,
    IPermissionChecker permissionChecker) : IRequestHandler<DeleteSavedViewCommand, Result>
{
    public async ValueTask<Result> Handle(DeleteSavedViewCommand command, CancellationToken cancellationToken)
    {
        var userId = currentUser.RequireUserId();
        var row = await dbContext.SavedTableViews
            .FirstOrDefaultAsync(view => view.Id == command.Id, cancellationToken);
        if (row is null || (!row.IsShared && row.UserId != userId))
        {
            return Result.Failure(Error.NotFound(CrmErrorCodes.SavedViewNotFound));
        }

        var requiredPermission = SavedViewRules.RequiredPermission(row.TableKey);
        if (requiredPermission is null)
        {
            return Result.Failure(Error.NotFound(CrmErrorCodes.SavedViewNotFound));
        }

        var organizationId = tenantContext.OrganizationId;
        if (!await permissionChecker.HasPermissionAsync(userId, organizationId, requiredPermission, cancellationToken))
        {
            return Result.Failure(Error.Forbidden(IdentityErrorCodes.PermissionDenied));
        }

        if (row.IsShared
            && !await permissionChecker.HasPermissionAsync(userId, organizationId, Permissions.OrgManage, cancellationToken))
        {
            return Result.Failure(Error.Forbidden(CrmErrorCodes.SavedViewShareNotPermitted));
        }

        dbContext.SavedTableViews.Remove(row);
        await dbContext.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
