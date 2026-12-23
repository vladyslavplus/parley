using Mediator;
using Microsoft.EntityFrameworkCore;
using Parley.Crm.Domain.SavedViews;
using Parley.Crm.Features.SavedViews.Shared;
using Parley.Crm.Persistence;
using Parley.Identity.Contracts.Authorization;
using Parley.Identity.Contracts.Errors;
using Parley.SharedKernel.Errors;
using Parley.SharedKernel.Persistence.Conventions;
using Parley.SharedKernel.Results;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Crm.Features.SavedViews.List;

public sealed class ListSavedViewsQueryHandler(
    CrmDbContext dbContext,
    ICurrentUser currentUser,
    ITenantContext tenantContext,
    IPermissionChecker permissionChecker)
    : IRequestHandler<ListSavedViewsQuery, Result<IReadOnlyList<SavedTableViewDto>>>
{
    public async ValueTask<Result<IReadOnlyList<SavedTableViewDto>>> Handle(
        ListSavedViewsQuery query,
        CancellationToken cancellationToken)
    {
        var tableKey = SavedViewRules.NormalizeTableKey(query.TableKey);
        var requiredPermission = SavedViewRules.RequiredPermission(tableKey);
        if (tableKey is null || !SavedViewTableKeys.IsKnown(tableKey) || requiredPermission is null)
        {
            return Result<IReadOnlyList<SavedTableViewDto>>.Failure(
                Error.ValidationWithFields(
                    ErrorCodes.ValidationFailed,
                    [new FieldError(nameof(ListSavedViewsQuery.TableKey), ErrorCodes.ValidationFailed)]));
        }

        var userId = currentUser.RequireUserId();
        if (!await permissionChecker.HasPermissionAsync(userId, tenantContext.OrganizationId, requiredPermission, cancellationToken))
        {
            return Result<IReadOnlyList<SavedTableViewDto>>.Failure(Error.Forbidden(IdentityErrorCodes.PermissionDenied));
        }

        var rows = await dbContext.SavedTableViews
            .AsNoTracking()
            .Where(view => view.TableKey == tableKey && (view.UserId == userId || view.IsShared))
            .OrderByDescending(view => view.IsShared)
            .ThenBy(view => view.NameNormalized)
            .Select(view => new
            {
                View = view,
                Version = EF.Property<uint>(view, PersistenceConstants.XminPropertyName),
            })
            .ToListAsync(cancellationToken);
        IReadOnlyList<SavedTableViewDto> views = rows
            .Select(row => SavedViewLookup.ToDto(row.View, userId, row.Version))
            .ToList();
        return Result<IReadOnlyList<SavedTableViewDto>>.Success(views);
    }
}
