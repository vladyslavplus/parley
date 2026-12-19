using Mediator;
using Parley.Crm.Domain.SavedViews;
using Parley.Crm.Features.SavedViews.Shared;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Crm.Features.SavedViews.Create;

/// <summary>Creates a private saved table view or, for organization administrators, a shared one.</summary>
/// <param name="TableKey">Table to save a view of.</param>
/// <param name="Name">Display name, unique per scope and table.</param>
/// <param name="IsShared">True for an organization-shared view.</param>
/// <param name="State">Typed table state.</param>
[PermissionOptOut(PermissionOptOutKind.AuthenticatedOnly)]
public sealed record CreateSavedViewCommand(
    string TableKey,
    string Name,
    bool IsShared,
    SavedTableViewState? State) : IRequest<Result<SavedTableViewDto>>;
