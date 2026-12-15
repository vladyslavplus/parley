using Mediator;
using Parley.Crm.Features.Imports.Shared;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Crm.Features.Imports.Get;

/// <summary>Status of one contact import. Only its requester can read it; others get not found.</summary>
[RequiresPermission(Permissions.ContactsWrite)]
public sealed record GetContactImportQuery(Guid Id) : IRequest<Result<CrmImportView>>;
