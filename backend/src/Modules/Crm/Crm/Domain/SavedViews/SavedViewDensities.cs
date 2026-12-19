namespace Parley.Crm.Domain.SavedViews;

/// <summary>Row density values a saved table view can store.</summary>
public static class SavedViewDensities
{
    public const string Compact = "compact";

    public const string Comfortable = "comfortable";

    /// <summary>Every supported density value, in declaration order.</summary>
    public static IReadOnlyList<string> All { get; } = [Compact, Comfortable];

    public static bool IsKnown(string? value) => value is Compact or Comfortable;
}
