using Parley.Crm.Domain.SavedViews;

namespace Parley.Crm.Features.SavedViews.Shared;

/// <summary>A saved table view returned by the saved views endpoints.</summary>
/// <param name="Id">Saved view identifier.</param>
/// <param name="TableKey">Table the view targets.</param>
/// <param name="Name">Display name.</param>
/// <param name="IsShared">True when the view is shared across the organization.</param>
/// <param name="IsOwner">True when the signed-in user owns the view.</param>
/// <param name="State">Typed table state.</param>
/// <param name="Version">Row version to send back on update; a stale row answers 409.</param>
public sealed record SavedTableViewDto(
    Guid Id,
    string TableKey,
    string Name,
    bool IsShared,
    bool IsOwner,
    SavedTableViewState State,
    uint Version);
