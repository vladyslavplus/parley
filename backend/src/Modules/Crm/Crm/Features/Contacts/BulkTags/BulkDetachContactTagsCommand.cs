using Mediator;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Crm.Features.Contacts.BulkTags;

/// <summary>
/// Detaches tags from several contacts. All-or-nothing: if any listed contact is missing or outside
/// the caller's scope, or any tag is missing, nothing changes. Detaching a missing link succeeds.
/// </summary>
/// <param name="ContactIds">Contacts whose tags are removed.</param>
/// <param name="TagIds">Tags to detach.</param>
[RequiresPermission(Permissions.ContactsWrite)]
public sealed record BulkDetachContactTagsCommand(IReadOnlyList<Guid> ContactIds, IReadOnlyList<Guid> TagIds) : IRequest<Result>;
