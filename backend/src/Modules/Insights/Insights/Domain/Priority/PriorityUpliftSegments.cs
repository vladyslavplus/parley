using Parley.Insights.Contracts.Scores;

namespace Parley.Insights.Domain.Priority;

/// <summary>Segment labels of the uplift model, shared with other modules through the contracts assembly.</summary>
public static class PriorityUpliftSegments
{
    public const string Persuadable = UpliftSegmentNames.Persuadable;

    public const string SureThing = UpliftSegmentNames.SureThing;

    public const string LostCause = UpliftSegmentNames.LostCause;

    public const string DoNotDisturb = UpliftSegmentNames.DoNotDisturb;

    /// <summary>Every uplift segment, in the order the scoring rules decide them.</summary>
    public static IReadOnlyList<string> All { get; } = UpliftSegmentNames.All;
}
