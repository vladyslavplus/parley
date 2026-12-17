using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Parley.Insights.Contracts.Errors;
using Parley.Insights.Domain.Ml;
using Parley.Insights.Options;
using Parley.Insights.Persistence;
using Parley.SharedKernel.BackgroundJobs;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Insights.Features.Clv.Refit.Run;

/// <summary>
/// Recurring sweep that fails CLV refit runs stuck in queued or running past <see cref="InsightsClvRefitOptions.RunStaleAfter"/>.
/// A lost job or a failed failure write would otherwise hold the organization's single active refit slot forever. The stale
/// runs are found across organizations by id; each one is then failed inside its own organization's tenant.
/// </summary>
public sealed class ClvRefitRunSweepJob(
    IMutableTenantContext tenantContext,
    InsightsDbContext dbContext,
    IOptions<InsightsClvRefitOptions> options,
    TimeProvider timeProvider) : TenantBackgroundJob(tenantContext)
{
    protected override bool PlatformWide => true;

    protected override async Task RunAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var staleBefore = now - options.Value.RunStaleAfter;
        var stale = await dbContext.ClvRefitRuns.IgnoreQueryFilters().AsNoTracking()
            .Where(run => ClvRefitRunStatuses.Active.Contains(run.Status) && (run.StartedAt ?? run.CreatedAt) < staleBefore)
            .Select(run => new { run.Id, run.OrganizationId })
            .ToListAsync(cancellationToken);

        foreach (var run in stale)
        {
            TenantContext.Set(run.OrganizationId);
            try
            {
                await dbContext.ClvRefitRuns
                    .Where(row => row.Id == run.Id && ClvRefitRunStatuses.Active.Contains(row.Status))
                    .ExecuteUpdateAsync(
                        setters => setters
                            .SetProperty(row => row.Status, ClvRefitRunStatuses.Failed)
                            .SetProperty(row => row.ErrorCode, InsightsErrorCodes.ClvRefitStale)
                            .SetProperty(row => row.CompletedAt, now),
                        cancellationToken);
            }
            finally
            {
                TenantContext.Clear();
                dbContext.ChangeTracker.Clear();
            }
        }
    }
}
