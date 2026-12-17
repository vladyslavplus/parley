namespace Parley.Insights.Shared;

/// <summary>Size limits of the insights module. Mappings and validators read the same values.</summary>
public static class InsightsLimits
{
    /// <summary>Short codes: scoring kind, mode, status, segment, suggested action, provenance.</summary>
    public const int CodeMaximumLength = 32;

    /// <summary>Stable error codes of a scoring run, such as insights.scoring.model_unavailable.</summary>
    public const int ErrorCodeMaximumLength = 64;

    /// <summary>Lifecycle status of a CLV refit run, such as queued or completed.</summary>
    public const int ClvRefitStatusMaximumLength = 16;

    /// <summary>Model names and versions.</summary>
    public const int VersionMaximumLength = 64;

    /// <summary>Uplift learner names, such as s_learner or t_learner_isotonic.</summary>
    public const int LearnerMaximumLength = 32;

    /// <summary>Rows per statement when the RFM snapshots of one organization day are written.</summary>
    public const int RfmWriteBatchSize = 500;

    /// <summary>Snapshot rows read per step when the priority list is built; the CRM fact reader takes at most this many contacts.</summary>
    public const int PriorityBatchSize = 200;

    /// <summary>Largest number of priority entries a caller can ask for at once.</summary>
    public const int MaximumTopLimit = 200;

    /// <summary>Largest contact cost or default conversion value in the ML settings.</summary>
    public const decimal MaximumEconomicAmount = 1_000_000m;

    /// <summary>Decimal places accepted for the economic settings.</summary>
    public const int EconomicDecimalPlaces = 2;

    /// <summary>Rows per insert when the priority items of one day are written.</summary>
    public const int PriorityWriteBatchSize = 500;

    /// <summary>Text form of an organization day in job arguments.</summary>
    public const string DayFormat = "yyyy-MM-dd";

    /// <summary>How long a priority rebuild waits before it retries after its day was busy with another run.</summary>
    public static readonly TimeSpan PriorityRebuildRetryDelay = TimeSpan.FromMinutes(1);

    /// <summary>How many times the demo seed tries to take the day lock before it gives up on the insights step.</summary>
    public const int DemoSeedLockAttempts = 120;

    /// <summary>Pause between two tries of the demo seed to take the day lock.</summary>
    public static readonly TimeSpan DemoSeedLockRetryDelay = TimeSpan.FromSeconds(1);
}
