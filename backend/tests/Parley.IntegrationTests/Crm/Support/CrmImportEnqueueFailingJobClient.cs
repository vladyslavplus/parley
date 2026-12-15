using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using Parley.Crm.Imports;

namespace Parley.IntegrationTests.Crm.Support;

/// <summary>Hangfire client that refuses only the CRM import job, so a start request fails after its row committed.</summary>
public sealed class CrmImportEnqueueFailingJobClient(IBackgroundJobClient inner) : IBackgroundJobClient
{
    private const string FailureMessage = "The job storage is unavailable.";

    public string Create(Job job, IState state) =>
        job.Type == typeof(CrmImportJob)
            ? throw new InvalidOperationException(FailureMessage)
            : inner.Create(job, state);

    public bool ChangeState(string jobId, IState state, string expectedState) => inner.ChangeState(jobId, state, expectedState);
}
