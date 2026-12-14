using Hangfire;
using Hangfire.States;
using Microsoft.Extensions.Options;
using Parley.Insights.Options;

namespace Parley.Insights.Features.Refresh;

/// <summary>Queues the refresh of one organization's RFM snapshot and priority list.</summary>
public sealed class InsightsDataRefreshScheduler(IBackgroundJobClient jobs, IOptions<InsightsJobOptions> options)
{
    public void Schedule(Guid organizationId)
    {
        var job = Hangfire.Common.Job.FromExpression<InsightsDataRefreshJob>(
            job => job.ExecuteAsync(organizationId, CancellationToken.None));
        jobs.Create(job, new EnqueuedState(options.Value.QueueName));
    }
}
