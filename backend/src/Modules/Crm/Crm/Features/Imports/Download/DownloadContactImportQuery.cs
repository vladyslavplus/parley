using Mediator;
using Parley.Crm.Features.Imports.Shared;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Crm.Features.Imports.Download;

/// <summary>Resolves the error report of a completed contact import for its requester.</summary>
[RequiresPermission(Permissions.ContactsWrite)]
public sealed record DownloadContactImportQuery(Guid Id) : IRequest<Result<CrmImportFile>>;
