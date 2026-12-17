using Hangfire;
using Hangfire.States;
using Microsoft.Extensions.Options;
using Parley.Insights.Options;

namespace Parley.Insights.Features.Clv.Refit.Run;

/// <summary>Queues the CLV refit job of one run on the configured queue.</summary>
public sealed class ClvRefitRunScheduler(IBackgroundJobClient jobs, IOptions<InsightsClvRefitOptions> options)
{
    public void Schedule(Guid organizationId, Guid runId)
    {
        var job = Hangfire.Common.Job.FromExpression<RunClvRefitJob>(
            job => job.ExecuteAsync(organizationId, runId, CancellationToken.None));
        jobs.Create(job, new EnqueuedState(options.Value.QueueName));
    }
}
