using Mediator;
using Parley.Crm.Domain.Imports;
using Parley.Crm.Features.Imports.Shared;
using Parley.SharedKernel.Results;

namespace Parley.Crm.Features.Imports.Preview;

public sealed class PreviewContactImportCommandHandler(CrmImportPreviewService previewService)
    : IRequestHandler<PreviewContactImportCommand, Result<CrmImportPreviewView>>
{
    public ValueTask<Result<CrmImportPreviewView>> Handle(PreviewContactImportCommand command, CancellationToken cancellationToken) =>
        new(previewService.PreviewAsync(CrmImportKinds.Contacts, command.Input, cancellationToken));
}
