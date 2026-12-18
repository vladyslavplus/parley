namespace Parley.Campaigns.Options;

/// <summary>Settings of scheduled campaign delivery and its sweep. Bind to the <c>Campaigns:Schedule</c> section.</summary>
public sealed class CampaignsScheduleOptions
{
    public const string SectionName = "Campaigns:Schedule";

    /// <summary>Default of <see cref="SweepInterval"/>.</summary>
    public static readonly TimeSpan DefaultSweepInterval = TimeSpan.FromMinutes(1);

    /// <summary>Shortest accepted sweep interval: one minute.</summary>
    public static readonly TimeSpan MinimumSweepInterval = TimeSpan.FromMinutes(1);

    /// <summary>Longest accepted sweep interval: sixty minutes.</summary>
    public static readonly TimeSpan MaximumSweepInterval = TimeSpan.FromHours(1);

    /// <summary>Default of <see cref="MaxLeadTime"/>.</summary>
    public static readonly TimeSpan DefaultMaxLeadTime = TimeSpan.FromDays(365);

    /// <summary>Longest accepted lead time of a scheduled send: ten years.</summary>
    public static readonly TimeSpan MaximumLeadTime = TimeSpan.FromDays(3650);

    /// <summary>
    /// How often the schedule sweep looks for due campaigns: whole minutes, one to sixty.
    /// </summary>
    public TimeSpan SweepInterval { get; set; } = DefaultSweepInterval;

    /// <summary>
    /// How far in the future a campaign may be scheduled: greater than zero and at most ten years.
    /// </summary>
    public TimeSpan MaxLeadTime { get; set; } = DefaultMaxLeadTime;
}
