using Mediator;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Crm.Features.Contacts.BulkTags;

/// <summary>
/// Attaches tags to several contacts. All-or-nothing: if any listed contact is missing or outside
/// the caller's scope, or any tag is missing, nothing changes.
/// </summary>
/// <param name="ContactIds">Contacts to tag.</param>
/// <param name="TagIds">Tags to attach.</param>
[RequiresPermission(Permissions.ContactsWrite)]
public sealed record BulkAttachContactTagsCommand(IReadOnlyList<Guid> ContactIds, IReadOnlyList<Guid> TagIds) : IRequest<Result>;
