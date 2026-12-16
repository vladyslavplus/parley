using Parley.Insights.Contracts.Clv;

namespace Parley.Insights.Domain.Ml;

/// <summary>
/// Classifies CLV scores into the four value × alive quadrants. The value cutoff is the configured quantile of the
/// organization's positive CLV values; a non-positive score is never high value. Both thresholds are inclusive.
/// </summary>
public static class ClvSegmentClassifier
{
    /// <summary>
    /// The quantile cutoff over the positive values, or over all values when none is positive; zero when the list is empty.
    /// Uses linear interpolation between neighbouring order statistics.
    /// </summary>
    public static decimal ComputeCutoff(IReadOnlyList<decimal> clvValues, decimal quantile)
    {
        ArgumentNullException.ThrowIfNull(clvValues);
        var positive = clvValues.Where(value => value > 0m).OrderBy(value => value).ToList();
        var source = positive.Count > 0 ? positive : clvValues.OrderBy(value => value).ToList();
        if (source.Count == 0)
        {
            return 0m;
        }

        if (source.Count == 1)
        {
            return source[0];
        }

        var position = quantile * (source.Count - 1);
        var lower = (int)Math.Floor(position);
        var upper = (int)Math.Ceiling(position);
        if (lower == upper)
        {
            return source[lower];
        }

        var fraction = position - lower;
        return source[lower] + ((source[upper] - source[lower]) * fraction);
    }

    /// <summary>One of the constants of <see cref="ClvSegmentNames"/> for a scored contact.</summary>
    public static string Classify(decimal clvValue, decimal pAlive, decimal valueCutoff, decimal aliveThreshold)
    {
        var isHighValue = clvValue >= valueCutoff && clvValue > 0m;
        var isAlive = pAlive >= aliveThreshold;
        return (isHighValue, isAlive) switch
        {
            (true, true) => ClvSegmentNames.HighValueActive,
            (true, false) => ClvSegmentNames.HighValueAtRisk,
            (false, true) => ClvSegmentNames.LowValueActive,
            (false, false) => ClvSegmentNames.LowValueAtRisk,
        };
    }
}
