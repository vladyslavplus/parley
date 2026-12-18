namespace Parley.Campaigns.Domain.Segments;

/// <summary>How a segment rule group combines its criteria and child groups.</summary>
public static class SegmentMatchModes
{
    /// <summary>Every criterion of the group must hold.</summary>
    public const string All = "all";

    /// <summary>At least one criterion of the group must hold.</summary>
    public const string Any = "any";

    /// <summary>Every supported match mode, in declaration order.</summary>
    public static IReadOnlyList<string> AllModes { get; } = [All, Any];

    public static bool IsKnown(string? value) => value is All or Any;
}
