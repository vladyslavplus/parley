using Mediator;
using Parley.Crm.Domain.Imports;
using Parley.Crm.Features.Imports.Shared;
using Parley.SharedKernel.Results;

namespace Parley.Crm.Features.Imports.Start;

public sealed class StartContactImportCommandHandler(CrmImportStarter starter)
    : IRequestHandler<StartContactImportCommand, Result<CrmImportView>>
{
    public ValueTask<Result<CrmImportView>> Handle(StartContactImportCommand command, CancellationToken cancellationToken) =>
        new(starter.StartAsync(CrmImportKinds.Contacts, command.Input, cancellationToken));
}
