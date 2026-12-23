using Parley.Crm.Domain.SavedViews;

namespace Parley.Api.Controllers.Crm.Requests;

/// <summary>Body of a saved table view create request.</summary>
/// <param name="TableKey">Table the view targets.</param>
/// <param name="Name">Display name.</param>
/// <param name="IsShared">True for an organization-shared view.</param>
/// <param name="State">Typed table state.</param>
public sealed record CreateSavedViewRequest(
    string? TableKey,
    string? Name,
    bool? IsShared,
    SavedTableViewState? State);
