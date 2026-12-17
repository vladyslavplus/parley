namespace Parley.Insights.Domain.Ml;

/// <summary>Lifecycle of a per-organization CLV refit run: queued, then running, then completed or failed.</summary>
public static class ClvRefitRunStatuses
{
    public const string Queued = "queued";

    public const string Running = "running";

    public const string Completed = "completed";

    public const string Failed = "failed";

    /// <summary>
    /// Statuses of a run that still holds the organization's single active refit slot. A list, not an array: an array inside
    /// an EF query binds the span overload of <c>Contains</c>, which the provider cannot translate.
    /// </summary>
    public static readonly IReadOnlyList<string> Active = [Queued, Running];

    /// <summary>Every refit run status.</summary>
    public static IReadOnlyList<string> All { get; } = [Queued, Running, Completed, Failed];
}
