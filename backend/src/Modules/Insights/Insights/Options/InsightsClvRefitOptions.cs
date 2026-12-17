namespace Parley.Insights.Options;

/// <summary>
/// Settings of the per-organization CLV refit. Bind to the <c>Insights:ClvRefit</c> section.
/// </summary>
public sealed class InsightsClvRefitOptions
{
    public const string SectionName = "Insights:ClvRefit";

    public const int MinimumBootstrapReplicates = 10;

    public const int MaximumBootstrapReplicates = 200;

    public const int MinimumTimeoutSeconds = 10;

    public const int MaximumTimeoutSeconds = 600;

    private const string DefaultQueueName = "default";

    /// <summary>Fewest customers with orders needed to fit an organization CLV model.</summary>
    public int MinimumCustomers { get; set; } = 50;

    /// <summary>Fewest repeat customers with positive spend needed for the Gamma-Gamma part of the fit.</summary>
    public int MinimumRepeatCustomers { get; set; } = 20;

    /// <summary>Largest number of customers one refit may send to the scoring service.</summary>
    public int MaximumCustomers { get; set; } = 50_000;

    /// <summary>Bootstrap replicates the scoring service draws for parameter uncertainty.</summary>
    public int BootstrapReplicates { get; set; } = 100;

    /// <summary>Timeout of one fit call against the scoring service, in seconds. A fit is never retried automatically.</summary>
    public int TimeoutSeconds { get; set; } = 120;

    /// <summary>
    /// A refit still queued or running after this long is failed by the sweep as stale, so it no longer blocks the organization.
    /// </summary>
    public TimeSpan RunStaleAfter { get; set; } = TimeSpan.FromHours(1);

    /// <summary>Hangfire queue the refit jobs are enqueued on. Must be a queue a server listens on.</summary>
    public string QueueName { get; set; } = DefaultQueueName;
}
