using Mediator;
using Parley.Crm.Domain.Imports;
using Parley.Crm.Features.Imports.Shared;
using Parley.Crm.Persistence;
using Parley.SharedKernel.Results;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Crm.Features.Imports.Get;

public sealed class GetContactImportQueryHandler(
    CrmDbContext dbContext,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : IRequestHandler<GetContactImportQuery, Result<CrmImportView>>
{
    public ValueTask<Result<CrmImportView>> Handle(GetContactImportQuery query, CancellationToken cancellationToken) =>
        new(CrmImportLookup.GetAsync(dbContext, currentUser, timeProvider, query.Id, CrmImportKinds.Contacts, cancellationToken));
}
