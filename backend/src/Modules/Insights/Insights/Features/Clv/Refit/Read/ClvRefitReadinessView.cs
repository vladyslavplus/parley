using Parley.Insights.Features.Clv.Refit.Shared;

namespace Parley.Insights.Features.Clv.Refit.Read;

/// <summary>
/// Whether the organization can start a CLV refit now, with the customer counts against the configured thresholds and the
/// active and latest runs. <c>Ready</c> is true when ML is on, no refit is active, the organization has at least the minimum
/// customers and repeat customers and does not exceed the maximum customer limit.
/// </summary>
public sealed record ClvRefitReadinessView(
    bool MlEnabled,
    bool Ready,
    int CustomersCount,
    int MinimumCustomers,
    int MaximumCustomers,
    int RepeatCustomersCount,
    int MinimumRepeatCustomers,
    Guid? ActiveRunId,
    ClvRefitRunView? LatestRun);
