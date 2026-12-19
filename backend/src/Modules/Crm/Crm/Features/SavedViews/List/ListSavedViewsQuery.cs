using Mediator;
using Parley.Crm.Features.SavedViews.Shared;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Crm.Features.SavedViews.List;

/// <summary>Lists the signed-in user's private views and the organization-shared views for one table.</summary>
/// <param name="TableKey">Table key of the list.</param>
[PermissionOptOut(PermissionOptOutKind.AuthenticatedOnly)]
public sealed record ListSavedViewsQuery(string TableKey) : IRequest<Result<IReadOnlyList<SavedTableViewDto>>>;
