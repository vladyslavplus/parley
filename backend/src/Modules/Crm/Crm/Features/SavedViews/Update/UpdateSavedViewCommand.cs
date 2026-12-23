using Mediator;
using Parley.Crm.Domain.SavedViews;
using Parley.Crm.Features.SavedViews.Shared;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Crm.Features.SavedViews.Update;

/// <summary>Replaces a saved table view's name, sharing flag and state, guarded by the row version.</summary>
/// <param name="Id">Saved view identifier.</param>
/// <param name="Name">New display name.</param>
/// <param name="IsShared">True for an organization-shared view.</param>
/// <param name="State">New typed table state.</param>
/// <param name="Version">Row version the client read.</param>
[PermissionOptOut(PermissionOptOutKind.AuthenticatedOnly)]
public sealed record UpdateSavedViewCommand(
    Guid Id,
    string Name,
    bool IsShared,
    SavedTableViewState? State,
    uint Version) : IRequest<Result<SavedTableViewDto>>;
