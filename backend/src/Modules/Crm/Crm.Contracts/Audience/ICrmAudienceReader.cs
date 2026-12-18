using Parley.Crm.Contracts.Metrics;

namespace Parley.Crm.Contracts.Audience;

/// <summary>
/// Keyset batch reader and aggregate counter of the eligible contacts that match an audience filter: live, with an
/// email address, and passing every criterion in SQL. Batches come in ascending contact id order; pass the last id of a
/// batch as <c>afterContactId</c>. <c>limit</c> must be between 1 and
/// <see cref="CrmCustomerMetricsContract.MaximumBatchSize"/>. Suppression lists belong to the caller.
/// <para>
/// Sanctioned use: the reader returns the contacts of the tenant without the user data scopes, so it backs
/// campaign audience counts and the campaigns audience freeze. A user-facing endpoint may call it only for an
/// aggregate count and a small sample of identifiers, and only for holders of the campaigns manage permission,
/// who already read every contact. Any other user-facing read goes through the scoped handlers.
/// </para>
/// </summary>
public interface ICrmAudienceReader
{
    Task<IReadOnlyList<CrmAudienceRow>> ReadEligibleBatchAsync(
        CrmAudienceFilter filter,
        Guid? afterContactId,
        int limit,
        CancellationToken cancellationToken);

    Task<CrmAudienceCountSample> CountAndSampleEligibleAsync(
        CrmAudienceFilter filter,
        int sampleSize,
        CancellationToken cancellationToken);
}
