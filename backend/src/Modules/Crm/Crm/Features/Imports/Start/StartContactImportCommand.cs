using Mediator;
using Parley.Crm.Features.Imports.Shared;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Crm.Features.Imports.Start;

/// <summary>Starts a contact CSV import and queues its background job.</summary>
[RequiresPermission(Permissions.ContactsWrite)]
public sealed record StartContactImportCommand(CrmImportRequestInput Input) : IRequest<Result<CrmImportView>>;
