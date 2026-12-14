namespace Parley.Campaigns.Options;

/// <summary>Settings of the attribution job and its sweeps. Bind to the <c>Campaigns:Attribution</c> section.</summary>
public sealed class CampaignsAttributionOptions
{
    public const string SectionName = "Campaigns:Attribution";

    private const string DefaultQueueName = "default";

    /// <summary>Longest an attribution run waits after the latest order change in its window before it is queued.</summary>
    public static readonly TimeSpan MaximumRefreshDebounce = TimeSpan.FromHours(1);

    /// <summary>Default of <see cref="RefreshDebounce"/>.</summary>
    public static readonly TimeSpan DefaultRefreshDebounce = TimeSpan.FromMinutes(2);

    /// <summary>Hangfire queue attribution jobs are enqueued on. Must be a queue a server listens on.</summary>
    public string QueueName { get; set; } = DefaultQueueName;

    /// <summary>Quiet time after the latest order change in a campaign window before its attribution run is queued: zero to one hour.</summary>
    public TimeSpan RefreshDebounce { get; set; } = DefaultRefreshDebounce;
}
