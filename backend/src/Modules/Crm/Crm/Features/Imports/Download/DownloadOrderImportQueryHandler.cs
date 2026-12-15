using Mediator;
using Parley.Crm.Domain.Imports;
using Parley.Crm.Features.Imports.Shared;
using Parley.Crm.Imports;
using Parley.Crm.Persistence;
using Parley.SharedKernel.Results;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Crm.Features.Imports.Download;

public sealed class DownloadOrderImportQueryHandler(
    CrmDbContext dbContext,
    ICurrentUser currentUser,
    CrmImportStorage storage,
    TimeProvider timeProvider) : IRequestHandler<DownloadOrderImportQuery, Result<CrmImportFile>>
{
    public ValueTask<Result<CrmImportFile>> Handle(DownloadOrderImportQuery query, CancellationToken cancellationToken) =>
        new(CrmImportLookup.DownloadAsync(
            dbContext,
            currentUser,
            storage,
            timeProvider,
            query.Id,
            CrmImportKinds.Orders,
            cancellationToken));
}
