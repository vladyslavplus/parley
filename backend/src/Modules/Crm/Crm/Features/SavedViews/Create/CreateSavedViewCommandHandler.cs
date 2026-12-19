using Mediator;
using Microsoft.EntityFrameworkCore;
using Parley.Crm.Contracts.Errors;
using Parley.Crm.Domain.SavedViews;
using Parley.Crm.Features.SavedViews.Shared;
using Parley.Crm.Persistence;
using Parley.Crm.Shared;
using Parley.Identity.Contracts.Authorization;
using Parley.Identity.Contracts.Errors;
using Parley.SharedKernel.Errors;
using Parley.SharedKernel.Results;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Crm.Features.SavedViews.Create;

public sealed class CreateSavedViewCommandHandler(
    CrmDbContext dbContext,
    ICurrentUser currentUser,
    ITenantContext tenantContext,
    IPermissionChecker permissionChecker)
    : IRequestHandler<CreateSavedViewCommand, Result<SavedTableViewDto>>
{
    public async ValueTask<Result<SavedTableViewDto>> Handle(
        CreateSavedViewCommand command,
        CancellationToken cancellationToken)
    {
        var tableKey = SavedViewRules.NormalizeTableKey(command.TableKey);
        var requiredPermission = SavedViewRules.RequiredPermission(tableKey);
        if (tableKey is null || !SavedViewTableKeys.IsKnown(tableKey) || requiredPermission is null)
        {
            return Result<SavedTableViewDto>.Failure(
                Error.ValidationWithFields(
                    ErrorCodes.ValidationFailed,
                    [new FieldError(nameof(CreateSavedViewCommand.TableKey), ErrorCodes.ValidationFailed)]));
        }

        var userId = currentUser.RequireUserId();
        var organizationId = tenantContext.OrganizationId;
        if (!await permissionChecker.HasPermissionAsync(userId, organizationId, requiredPermission, cancellationToken))
        {
            return Result<SavedTableViewDto>.Failure(Error.Forbidden(IdentityErrorCodes.PermissionDenied));
        }

        if (command.IsShared
            && !await permissionChecker.HasPermissionAsync(userId, organizationId, Permissions.OrgManage, cancellationToken))
        {
            return Result<SavedTableViewDto>.Failure(Error.Forbidden(CrmErrorCodes.SavedViewShareNotPermitted));
        }

        if (!SavedViewRules.IsValidName(command.Name))
        {
            return Result<SavedTableViewDto>.Failure(
                Error.ValidationWithFields(
                    ErrorCodes.ValidationFailed,
                    [new FieldError(nameof(CreateSavedViewCommand.Name), ErrorCodes.ValidationFailed)]));
        }

        if (!SavedViewRules.TryNormalizeState(command.State, tableKey, out var state, out var invalidField))
        {
            return Result<SavedTableViewDto>.Failure(Error.ValidationWithFields(
                ErrorCodes.ValidationFailed,
                [new FieldError(
                    invalidField is null
                        ? nameof(CreateSavedViewCommand.State)
                        : $"{nameof(CreateSavedViewCommand.State)}.{invalidField}",
                    ErrorCodes.ValidationFailed)]));
        }

        var countQuery = command.IsShared
            ? dbContext.SavedTableViews.Where(view => view.TableKey == tableKey && view.IsShared)
            : dbContext.SavedTableViews.Where(view => view.TableKey == tableKey && !view.IsShared && view.UserId == userId);
        if (await countQuery.CountAsync(cancellationToken) >= CrmLimits.SavedViewsPerUserTableMaximum)
        {
            return Result<SavedTableViewDto>.Failure(Error.Validation(CrmErrorCodes.SavedViewLimitExceeded));
        }

        var name = command.Name.Trim();
        var view = new SavedTableView
        {
            OrganizationId = organizationId,
            UserId = userId,
            TableKey = tableKey,
            Name = name,
            NameNormalized = name.ToLowerInvariant(),
            IsShared = command.IsShared,
            State = state,
        };
        dbContext.SavedTableViews.Add(view);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (SavedViewRules.IsNameViolation(exception))
        {
            return Result<SavedTableViewDto>.Failure(Error.Conflict(CrmErrorCodes.SavedViewNameTaken));
        }

        var dto = await SavedViewLookup.FindViewAsync(dbContext, view.Id, userId, cancellationToken);
        return dto is null
            ? Result<SavedTableViewDto>.Failure(Error.NotFound(CrmErrorCodes.SavedViewNotFound))
            : Result<SavedTableViewDto>.Success(dto);
    }
}
