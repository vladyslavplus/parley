namespace Parley.Insights.Domain.Priority;

/// <summary>
/// Turns raw values into mid-rank percentiles on [0, 1]. Ties share the average of their 0-based positions, and the
/// mid-rank position adds half a step so every percentile is strictly inside (0, 1), including one item and all-tied
/// groups, and the distribution never depends on input order.
/// </summary>
public static class RankNormalizer
{
    public static Dictionary<Guid, decimal> Normalize(IReadOnlyList<(Guid ContactId, decimal Value)> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Count == 0)
        {
            return new Dictionary<Guid, decimal>();
        }

        var ordered = values.OrderBy(entry => entry.Value).ToList();
        var result = new Dictionary<Guid, decimal>(ordered.Count);
        var start = 0;
        while (start < ordered.Count)
        {
            var end = start;
            while (end + 1 < ordered.Count && ordered[end + 1].Value == ordered[start].Value)
            {
                end++;
            }

            var averageRank = (start + end) / 2m;
            var normalized = (averageRank + 0.5m) / ordered.Count;
            for (var index = start; index <= end; index++)
            {
                result[ordered[index].ContactId] = normalized;
            }

            start = end + 1;
        }

        return result;
    }
}
