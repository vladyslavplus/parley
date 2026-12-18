namespace Parley.Campaigns.Options;

/// <summary>Settings of the signed inbound email-events webhook. Bind to the <c>Campaigns:DeliveryWebhook</c> section.</summary>
public sealed class CampaignsDeliveryWebhookOptions
{
    public const string SectionName = "Campaigns:DeliveryWebhook";

    /// <summary>Smallest accepted replay window.</summary>
    public static readonly TimeSpan MinimumReplayWindow = TimeSpan.FromMinutes(1);

    /// <summary>Largest accepted replay window.</summary>
    public static readonly TimeSpan MaximumReplayWindow = TimeSpan.FromHours(1);

    /// <summary>Default of <see cref="ReplayWindow"/>.</summary>
    public static readonly TimeSpan DefaultReplayWindow = TimeSpan.FromMinutes(5);

    /// <summary>Smallest accepted rate-limit permit count.</summary>
    public const int MinimumPermitLimit = 1;

    /// <summary>Largest accepted rate-limit permit count.</summary>
    public const int MaximumPermitLimit = 10_000;

    /// <summary>Default of <see cref="PermitLimit"/>.</summary>
    public const int DefaultPermitLimit = 300;

    /// <summary>Shortest rate-limit window.</summary>
    public static readonly TimeSpan MinimumWindow = TimeSpan.FromSeconds(1);

    /// <summary>Longest rate-limit window.</summary>
    public static readonly TimeSpan MaximumWindow = TimeSpan.FromHours(1);

    /// <summary>Default of <see cref="Window"/>.</summary>
    public static readonly TimeSpan DefaultWindow = TimeSpan.FromMinutes(1);

    /// <summary>How far after the server clock an event's occurred-at instant may lie.</summary>
    public static readonly TimeSpan OccurredAtFutureTolerance = TimeSpan.FromMinutes(5);

    /// <summary>How far from the server clock a request timestamp may lie.</summary>
    public TimeSpan ReplayWindow { get; set; } = DefaultReplayWindow;

    /// <summary>Requests per client address allowed in one rate-limit window.</summary>
    public int PermitLimit { get; set; } = DefaultPermitLimit;

    /// <summary>Length of the rate-limit window.</summary>
    public TimeSpan Window { get; set; } = DefaultWindow;
}
