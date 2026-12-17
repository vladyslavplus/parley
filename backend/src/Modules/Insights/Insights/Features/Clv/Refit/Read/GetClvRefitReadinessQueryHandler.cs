using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Parley.Crm.Contracts.Metrics;
using Parley.Insights.Domain.Ml;
using Parley.Insights.Features.Clv.Refit.Shared;
using Parley.Insights.Options;
using Parley.Insights.Persistence;
using Parley.SharedKernel.Results;

namespace Parley.Insights.Features.Clv.Refit.Read;

public sealed class GetClvRefitReadinessQueryHandler(
    InsightsDbContext dbContext,
    ICrmCustomerMetricsReader metrics,
    IOptions<InsightsClvRefitOptions> options,
    TimeProvider timeProvider) : IRequestHandler<GetClvRefitReadinessQuery, Result<ClvRefitReadinessView>>
{
    public async ValueTask<Result<ClvRefitReadinessView>> Handle(
        GetClvRefitReadinessQuery query,
        CancellationToken cancellationToken)
    {
        var refit = options.Value;
        var mlEnabled = await dbContext.MlSettings.AsNoTracking()
            .AnyAsync(row => row.MlEnabled, cancellationToken);
        var (customers, repeatCustomers) = await ClvRefitPopulation.CountAsync(
            metrics,
            timeProvider.GetUtcNow(),
            cancellationToken);

        var activeRunId = await dbContext.ClvRefitRuns.AsNoTracking()
            .Where(run => ClvRefitRunStatuses.Active.Contains(run.Status))
            .OrderByDescending(run => run.CreatedAt)
            .ThenByDescending(run => run.Id)
            .Select(run => (Guid?)run.Id)
            .FirstOrDefaultAsync(cancellationToken);
        var latestRun = await dbContext.ClvRefitRuns.AsNoTracking()
            .OrderByDescending(run => run.CreatedAt)
            .ThenByDescending(run => run.Id)
            .FirstOrDefaultAsync(cancellationToken);
        var ready = mlEnabled
            && activeRunId is null
            && customers >= refit.MinimumCustomers
            && customers <= refit.MaximumCustomers
            && repeatCustomers >= refit.MinimumRepeatCustomers;
        return Result<ClvRefitReadinessView>.Success(new ClvRefitReadinessView(
            mlEnabled,
            ready,
            customers,
            refit.MinimumCustomers,
            refit.MaximumCustomers,
            repeatCustomers,
            refit.MinimumRepeatCustomers,
            activeRunId,
            latestRun is null ? null : ClvRefitRunView.From(latestRun)));
    }
}
