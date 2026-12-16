namespace Parley.Crm.Options;

/// <summary>Settings of the signed inbound order webhook. Bind to the <c>Crm:OrderWebhook</c> section.</summary>
public sealed class CrmOrderWebhookOptions
{
    public const string SectionName = "Crm:OrderWebhook";

    /// <summary>Largest accepted replay window.</summary>
    public static readonly TimeSpan MaximumReplayWindow = TimeSpan.FromHours(1);

    /// <summary>Default of <see cref="ReplayWindow"/>.</summary>
    public static readonly TimeSpan DefaultReplayWindow = TimeSpan.FromMinutes(5);

    /// <summary>Default of <see cref="PermitLimit"/>.</summary>
    public const int DefaultPermitLimit = 300;

    /// <summary>Default of <see cref="Window"/>.</summary>
    public static readonly TimeSpan DefaultWindow = TimeSpan.FromMinutes(1);

    /// <summary>How far from the server clock a request timestamp may lie.</summary>
    public TimeSpan ReplayWindow { get; set; } = DefaultReplayWindow;

    /// <summary>Requests per client address allowed in one rate-limit window.</summary>
    public int PermitLimit { get; set; } = DefaultPermitLimit;

    /// <summary>Length of the rate-limit window.</summary>
    public TimeSpan Window { get; set; } = DefaultWindow;
}
