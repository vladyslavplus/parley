using Mediator;
using Parley.Crm.Domain.Imports;
using Parley.Crm.Features.Imports.Shared;
using Parley.SharedKernel.Results;

namespace Parley.Crm.Features.Imports.Start;

public sealed class StartOrderImportCommandHandler(CrmImportStarter starter)
    : IRequestHandler<StartOrderImportCommand, Result<CrmImportView>>
{
    public ValueTask<Result<CrmImportView>> Handle(StartOrderImportCommand command, CancellationToken cancellationToken) =>
        new(starter.StartAsync(CrmImportKinds.Orders, command.Input, cancellationToken));
}
