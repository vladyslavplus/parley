using Mediator;
using Parley.Crm.Domain.Imports;
using Parley.Crm.Features.Imports.Shared;
using Parley.Crm.Imports;
using Parley.Crm.Persistence;
using Parley.SharedKernel.Results;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Crm.Features.Imports.Download;

public sealed class DownloadContactImportQueryHandler(
    CrmDbContext dbContext,
    ICurrentUser currentUser,
    CrmImportStorage storage,
    TimeProvider timeProvider) : IRequestHandler<DownloadContactImportQuery, Result<CrmImportFile>>
{
    public ValueTask<Result<CrmImportFile>> Handle(DownloadContactImportQuery query, CancellationToken cancellationToken) =>
        new(CrmImportLookup.DownloadAsync(
            dbContext,
            currentUser,
            storage,
            timeProvider,
            query.Id,
            CrmImportKinds.Contacts,
            cancellationToken));
}
