using Mediator;
using Parley.Crm.Features.Imports.Shared;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Crm.Features.Imports.Start;

/// <summary>Starts an order CSV import and queues its background job.</summary>
[RequiresPermission(Permissions.OrdersWrite)]
public sealed record StartOrderImportCommand(CrmImportRequestInput Input) : IRequest<Result<CrmImportView>>;
