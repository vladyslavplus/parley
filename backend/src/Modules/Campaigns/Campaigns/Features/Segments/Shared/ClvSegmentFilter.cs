using Parley.Campaigns.Domain.Segments;
using Parley.Crm.Contracts.Audience;
using Parley.Insights.Contracts.Clv;

namespace Parley.Campaigns.Features.Segments.Shared;

/// <summary>
/// Applies the CLV segment filter of a definition to rows that already pass the other filters. The segments come from the
/// CLV segment reader; a contact without a CLV score is in no CLV segment and never matches a filter.
/// </summary>
public static class ClvSegmentFilter
{
    /// <summary>
    /// Filters the rows by CLV segment. The caller resolves the active CLV run once per audience and passes the same value
    /// to every batch, so the batches of one audience never mix two CLV runs.
    /// </summary>
    public static async Task<IReadOnlyList<CrmAudienceRow>> ApplyAsync(
        IReadOnlyList<CrmAudienceRow> rows,
        SegmentDefinition definition,
        IClvSegmentReader clvSegments,
        Guid? clvRunId,
        CancellationToken cancellationToken)
    {
        if (!SegmentAudienceRules.NeedsClv(definition) || rows.Count == 0)
        {
            return rows;
        }

        var segments = await clvSegments.ReadSegmentsForBatchAsync(
            rows.Select(row => row.ContactId).ToList(),
            clvRunId,
            cancellationToken);
        return rows
            .Where(row => segments.TryGetValue(row.ContactId, out var segment)
                && definition.ClvSegments.Contains(segment, StringComparer.Ordinal))
            .ToList();
    }
}
