using Parley.Crm.Domain.SavedViews;

namespace Parley.Api.Controllers.Crm.Requests;

/// <summary>Body of a saved table view replace request.</summary>
/// <param name="Name">Display name.</param>
/// <param name="IsShared">True for an organization-shared view.</param>
/// <param name="State">Typed table state.</param>
/// <param name="Version">Row version the client read.</param>
public sealed record UpdateSavedViewRequest(
    string? Name,
    bool? IsShared,
    SavedTableViewState? State,
    uint? Version);
