using Parley.Crm.Contracts.Metrics;
using Parley.Insights.Features.Scoring.Run;

namespace Parley.Insights.Features.Clv.Refit.Shared;

/// <summary>
/// The organization's customer population a CLV refit is fitted on: live contacts with at least one order, and the repeat
/// customers whose frequency is positive and whose average repeat spend is positive (the Gamma-Gamma inputs).
/// </summary>
public static class ClvRefitPopulation
{
    /// <summary>Contacts read per keyset batch from the CRM metrics reader.</summary>
    public const int BatchSize = CrmCustomerMetricsContract.MaximumBatchSize;

    /// <summary>True for a customer with at least two purchase days and positive average repeat spend.</summary>
    public static bool IsRepeatCustomer(CrmCustomerMetricsRow row) =>
        row.PurchaseDayCount >= 2 && row.AvgRepeatOrderValue > 0m;

    /// <summary>Counts the organization's customers with orders and repeat customers as of the given instant, keyset paged.</summary>
    public static async Task<(int Customers, int RepeatCustomers)> CountAsync(
        ICrmCustomerMetricsReader metrics,
        DateTimeOffset asOf,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(metrics);
        var customers = 0;
        var repeatCustomers = 0;
        Guid? after = null;
        while (true)
        {
            var batch = await metrics.ReadBatchAsync(after, BatchSize, asOf, cancellationToken);
            if (batch.Count == 0)
            {
                break;
            }

            foreach (var row in batch)
            {
                if (!ScoringFeatureMapper.HasOrders(row))
                {
                    continue;
                }

                customers++;
                if (IsRepeatCustomer(row))
                {
                    repeatCustomers++;
                }
            }

            after = batch[^1].ContactId;
            if (batch.Count < BatchSize)
            {
                break;
            }
        }

        return (customers, repeatCustomers);
    }
}
