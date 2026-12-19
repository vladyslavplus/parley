using Mediator;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Crm.Features.SavedViews.Delete;

/// <summary>Deletes a private saved view of the signed-in user or, for organization administrators, a shared one.</summary>
/// <param name="Id">Saved view identifier.</param>
[PermissionOptOut(PermissionOptOutKind.AuthenticatedOnly)]
public sealed record DeleteSavedViewCommand(Guid Id) : IRequest<Result>;
