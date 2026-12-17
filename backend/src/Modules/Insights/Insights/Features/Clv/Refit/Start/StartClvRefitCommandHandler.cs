using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using Parley.Crm.Contracts.Metrics;
using Parley.Insights.Contracts.Audit;
using Parley.Insights.Contracts.Errors;
using Parley.Insights.Domain.Ml;
using Parley.Insights.Features.Clv.Refit.Run;
using Parley.Insights.Features.Clv.Refit.Shared;
using Parley.Insights.Options;
using Parley.Insights.Persistence;
using Parley.SharedKernel.Outbox.Audit;
using Parley.SharedKernel.Outbox.Publishing;
using Parley.SharedKernel.Results;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Insights.Features.Clv.Refit.Start;

public sealed class StartClvRefitCommandHandler(
    InsightsDbContext dbContext,
    ITenantContext tenantContext,
    ICurrentUser currentUser,
    ICrmCustomerMetricsReader metrics,
    ClvRefitRunScheduler scheduler,
    IModuleOutbox<InsightsDbContext> outbox,
    IOptions<InsightsClvRefitOptions> options,
    TimeProvider timeProvider) : IRequestHandler<StartClvRefitCommand, Result<ClvRefitRunView>>
{
    public async ValueTask<Result<ClvRefitRunView>> Handle(StartClvRefitCommand command, CancellationToken cancellationToken)
    {
        var organizationId = tenantContext.OrganizationId;
        var mlEnabled = await dbContext.MlSettings.AsNoTracking()
            .AnyAsync(row => row.MlEnabled, cancellationToken);
        if (!mlEnabled)
        {
            return Result<ClvRefitRunView>.Failure(Error.Validation(InsightsErrorCodes.ClvRefitMlDisabled));
        }

        var activeExists = await dbContext.ClvRefitRuns.AnyAsync(
            row => ClvRefitRunStatuses.Active.Contains(row.Status),
            cancellationToken);
        if (activeExists)
        {
            return Result<ClvRefitRunView>.Failure(Error.Conflict(InsightsErrorCodes.ClvRefitAlreadyRunning));
        }

        var refit = options.Value;
        var (customers, repeatCustomers) = await ClvRefitPopulation.CountAsync(
            metrics,
            timeProvider.GetUtcNow(),
            cancellationToken);
        if (customers < refit.MinimumCustomers || repeatCustomers < refit.MinimumRepeatCustomers)
        {
            return Result<ClvRefitRunView>.Failure(Error.Validation(InsightsErrorCodes.ClvRefitInsufficientData));
        }

        if (customers > refit.MaximumCustomers)
        {
            return Result<ClvRefitRunView>.Failure(Error.Validation(InsightsErrorCodes.ClvRefitTooManyCustomers));
        }

        var actorId = currentUser.RequireUserId();
        var run = new ClvRefitRun
        {
            OrganizationId = organizationId,
            Status = ClvRefitRunStatuses.Queued,
            StartedBy = actorId,
        };
        dbContext.ClvRefitRuns.Add(run);
        outbox.AddAuditRecorded(
            actorId,
            organizationId,
            InsightsAuditActions.ClvRefitStarted,
            timeProvider,
            InsightsAuditTargetTypes.ClvRefitRun,
            run.Id);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two starts raced: the partial unique index keeps one active refit, and the loser sees the conflict.
            return Result<ClvRefitRunView>.Failure(Error.Conflict(InsightsErrorCodes.ClvRefitAlreadyRunning));
        }

        scheduler.Schedule(organizationId, run.Id);
        return Result<ClvRefitRunView>.Success(ClvRefitRunView.From(run));
    }
}
