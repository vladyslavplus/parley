using Mediator;
using Microsoft.EntityFrameworkCore;
using Parley.Insights.Contracts.Errors;
using Parley.Insights.Features.Clv.Refit.Shared;
using Parley.Insights.Persistence;
using Parley.SharedKernel.Results;

namespace Parley.Insights.Features.Clv.Refit.Read;

public sealed class GetClvRefitRunQueryHandler(InsightsDbContext dbContext)
    : IRequestHandler<GetClvRefitRunQuery, Result<ClvRefitRunView>>
{
    public async ValueTask<Result<ClvRefitRunView>> Handle(GetClvRefitRunQuery query, CancellationToken cancellationToken)
    {
        var run = await dbContext.ClvRefitRuns.AsNoTracking()
            .FirstOrDefaultAsync(row => row.Id == query.RunId, cancellationToken);
        return run is null
            ? Result<ClvRefitRunView>.Failure(Error.NotFound(InsightsErrorCodes.ClvRefitNotFound))
            : Result<ClvRefitRunView>.Success(ClvRefitRunView.From(run));
    }
}
