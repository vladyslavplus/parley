using Hangfire;
using Hangfire.States;
using Microsoft.Extensions.Options;
using Parley.Crm.Options;

namespace Parley.Crm.Imports;

/// <summary>
/// Queues CSV import jobs. Called after the import row commits, so the job always finds its row.
/// The job is idempotent: a completed or expired import does nothing and a retry resumes cleanly.
/// </summary>
public sealed class CrmImportScheduler(IBackgroundJobClient jobs, IOptions<CrmImportOptions> options)
{
    public void Schedule(Guid organizationId, Guid importId)
    {
        var job = Hangfire.Common.Job.FromExpression<CrmImportJob>(
            job => job.ExecuteAsync(organizationId, importId, null, CancellationToken.None));
        jobs.Create(job, new EnqueuedState(options.Value.QueueName));
    }
}
