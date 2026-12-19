using Mediator;
using Microsoft.EntityFrameworkCore;
using Parley.Crm.Contracts.Errors;
using Parley.Crm.Features.SavedViews.Shared;
using Parley.Crm.Persistence;
using Parley.Crm.Shared;
using Parley.Identity.Contracts.Authorization;
using Parley.Identity.Contracts.Errors;
using Parley.SharedKernel.Errors;
using Parley.SharedKernel.Persistence.Conventions;
using Parley.SharedKernel.Results;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Crm.Features.SavedViews.Update;

public sealed class UpdateSavedViewCommandHandler(
    CrmDbContext dbContext,
    ICurrentUser currentUser,
    ITenantContext tenantContext,
    IPermissionChecker permissionChecker)
    : IRequestHandler<UpdateSavedViewCommand, Result<SavedTableViewDto>>
{
    public async ValueTask<Result<SavedTableViewDto>> Handle(
        UpdateSavedViewCommand command,
        CancellationToken cancellationToken)
    {
        var userId = currentUser.RequireUserId();
        var row = await dbContext.SavedTableViews
            .FirstOrDefaultAsync(view => view.Id == command.Id, cancellationToken);
        if (row is null || (!row.IsShared && row.UserId != userId))
        {
            return Result<SavedTableViewDto>.Failure(Error.NotFound(CrmErrorCodes.SavedViewNotFound));
        }

        var requiredPermission = SavedViewRules.RequiredPermission(row.TableKey);
        if (requiredPermission is null)
        {
            return Result<SavedTableViewDto>.Failure(Error.NotFound(CrmErrorCodes.SavedViewNotFound));
        }

        var organizationId = tenantContext.OrganizationId;
        if (!await permissionChecker.HasPermissionAsync(userId, organizationId, requiredPermission, cancellationToken))
        {
            return Result<SavedTableViewDto>.Failure(Error.Forbidden(IdentityErrorCodes.PermissionDenied));
        }

        if ((row.IsShared || command.IsShared)
            && !await permissionChecker.HasPermissionAsync(userId, organizationId, Permissions.OrgManage, cancellationToken))
        {
            return Result<SavedTableViewDto>.Failure(Error.Forbidden(CrmErrorCodes.SavedViewShareNotPermitted));
        }

        if (!SavedViewRules.IsValidName(command.Name))
        {
            return Result<SavedTableViewDto>.Failure(
                Error.ValidationWithFields(
                    ErrorCodes.ValidationFailed,
                    [new FieldError(nameof(UpdateSavedViewCommand.Name), ErrorCodes.ValidationFailed)]));
        }

        if (!SavedViewRules.TryNormalizeState(command.State, row.TableKey, out var state, out var invalidField))
        {
            return Result<SavedTableViewDto>.Failure(Error.ValidationWithFields(
                ErrorCodes.ValidationFailed,
                [new FieldError(
                    invalidField is null
                        ? nameof(UpdateSavedViewCommand.State)
                        : $"{nameof(UpdateSavedViewCommand.State)}.{invalidField}",
                    ErrorCodes.ValidationFailed)]));
        }

        if (row.IsShared != command.IsShared)
        {
            var destinationCountQuery = command.IsShared
                ? dbContext.SavedTableViews.Where(view =>
                    view.TableKey == row.TableKey && view.IsShared && view.Id != row.Id)
                : dbContext.SavedTableViews.Where(view =>
                    view.TableKey == row.TableKey && !view.IsShared && view.UserId == userId && view.Id != row.Id);
            if (await destinationCountQuery.CountAsync(cancellationToken) >= CrmLimits.SavedViewsPerUserTableMaximum)
            {
                return Result<SavedTableViewDto>.Failure(Error.Validation(CrmErrorCodes.SavedViewLimitExceeded));
            }

            if (row.IsShared && !command.IsShared)
            {
                row.UserId = userId;
            }
        }

        var name = command.Name.Trim();
        row.Name = name;
        row.NameNormalized = name.ToLowerInvariant();
        row.IsShared = command.IsShared;
        row.State = state;
        var entry = dbContext.Entry(row);
        entry.Property<uint>(PersistenceConstants.XminPropertyName).OriginalValue = command.Version;
        entry.State = EntityState.Modified;
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result<SavedTableViewDto>.Failure(Error.Conflict(CrmErrorCodes.SavedViewVersionConflict));
        }
        catch (DbUpdateException exception) when (SavedViewRules.IsNameViolation(exception))
        {
            return Result<SavedTableViewDto>.Failure(Error.Conflict(CrmErrorCodes.SavedViewNameTaken));
        }

        var dto = await SavedViewLookup.FindViewAsync(dbContext, row.Id, userId, cancellationToken);
        return dto is null
            ? Result<SavedTableViewDto>.Failure(Error.NotFound(CrmErrorCodes.SavedViewNotFound))
            : Result<SavedTableViewDto>.Success(dto);
    }
}
