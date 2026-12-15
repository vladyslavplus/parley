using Mediator;
using Parley.Crm.Features.Imports.Shared;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Crm.Features.Imports.Preview;

/// <summary>Validates a contact CSV import without writing anything.</summary>
[RequiresPermission(Permissions.ContactsWrite)]
public sealed record PreviewContactImportCommand(CrmImportRequestInput Input) : IRequest<Result<CrmImportPreviewView>>;
