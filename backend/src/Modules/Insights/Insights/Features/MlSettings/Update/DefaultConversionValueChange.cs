namespace Parley.Insights.Features.MlSettings.Update;

/// <summary>A requested default conversion value change. A null <see cref="Value"/> clears the stored value.</summary>
/// <param name="Value">The new positive value, or null to clear it.</param>
public sealed record DefaultConversionValueChange(decimal? Value);
