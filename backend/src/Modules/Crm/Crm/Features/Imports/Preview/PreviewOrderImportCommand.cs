using Mediator;
using Parley.Crm.Features.Imports.Shared;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Crm.Features.Imports.Preview;

/// <summary>Validates an order CSV import without writing anything.</summary>
[RequiresPermission(Permissions.OrdersWrite)]
public sealed record PreviewOrderImportCommand(CrmImportRequestInput Input) : IRequest<Result<CrmImportPreviewView>>;
