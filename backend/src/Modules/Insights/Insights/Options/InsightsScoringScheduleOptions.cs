namespace Parley.Insights.Options;

/// <summary>Settings of the scheduled scoring sweep and freshness status. Bind to the <c>Insights:Scoring:Schedule</c> section.</summary>
public sealed class InsightsScoringScheduleOptions
{
    public const string SectionName = "Insights:Scoring:Schedule";

    public const int MinimumDailyRunLocalHour = 0;

    public const int MaximumDailyRunLocalHour = 23;

    public static readonly TimeSpan MaximumChangeDebounce = TimeSpan.FromHours(24);

    public static readonly TimeSpan MaximumMinimumInterval = TimeSpan.FromHours(24);

    public static readonly TimeSpan MinimumStaleAfter = TimeSpan.FromHours(1);

    public static readonly TimeSpan MaximumStaleAfter = TimeSpan.FromDays(30);

    public static readonly TimeSpan DefaultChangeDebounce = TimeSpan.FromMinutes(15);

    public static readonly TimeSpan DefaultMinimumInterval = TimeSpan.FromHours(1);

    public static readonly TimeSpan DefaultStaleAfter = TimeSpan.FromHours(36);

    public const int DefaultDailyRunLocalHour = 3;

    /// <summary>Whether the recurring sweep enqueues scoring runs.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Local hour of the organization at or after which the daily run becomes due.</summary>
    public int DailyRunLocalHour { get; set; } = DefaultDailyRunLocalHour;

    /// <summary>Quiet time after the latest order change before a changed organization is scored.</summary>
    public TimeSpan ChangeDebounce { get; set; } = DefaultChangeDebounce;

    /// <summary>Minimum time between the end of any run and the next scheduled start.</summary>
    public TimeSpan MinimumInterval { get; set; } = DefaultMinimumInterval;

    /// <summary>Age of the last completed run after which the scores are reported stale.</summary>
    public TimeSpan StaleAfter { get; set; } = DefaultStaleAfter;
}
