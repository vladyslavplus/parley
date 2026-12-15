using Mediator;
using Parley.Crm.Domain.Imports;
using Parley.Crm.Features.Imports.Shared;
using Parley.SharedKernel.Results;

namespace Parley.Crm.Features.Imports.Preview;

public sealed class PreviewOrderImportCommandHandler(CrmImportPreviewService previewService)
    : IRequestHandler<PreviewOrderImportCommand, Result<CrmImportPreviewView>>
{
    public ValueTask<Result<CrmImportPreviewView>> Handle(PreviewOrderImportCommand command, CancellationToken cancellationToken) =>
        new(previewService.PreviewAsync(CrmImportKinds.Orders, command.Input, cancellationToken));
}
