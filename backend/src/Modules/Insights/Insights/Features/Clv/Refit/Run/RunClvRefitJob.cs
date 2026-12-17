using Parley.SharedKernel.BackgroundJobs;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Insights.Features.Clv.Refit.Run;

/// <summary>
/// The CLV refit of one organization, enqueued by the start command. Runs under the tenant of the run, so every read and
/// write of the refit is scoped to its organization.
/// </summary>
public sealed class RunClvRefitJob(IMutableTenantContext tenantContext, ClvRefitRunner runner)
    : TenantBackgroundJob(tenantContext)
{
    private Guid _runId;

    /// <summary>Entry point enqueued by the start command. The run id is the only argument that differs between runs.</summary>
    public Task ExecuteAsync(Guid organizationId, Guid runId, CancellationToken cancellationToken)
    {
        _runId = runId;
        return ExecuteAsync(organizationId, cancellationToken);
    }

    protected override Task RunAsync(CancellationToken cancellationToken) => runner.RunAsync(_runId, cancellationToken);
}
