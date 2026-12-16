using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Parley.Insights.Contracts.Clv;
using Parley.Insights.Contracts.Scores;
using Parley.Insights.Domain.Ml;
using Parley.Insights.Features.Daily;
using Parley.Insights.Features.Scoring.Shared;
using Parley.Insights.Options;
using Parley.Insights.Persistence;

namespace Parley.Insights.Features.Clv.Segments;

/// <summary>
/// The CLV segment reader the CRM, campaigns and insights read paths use. Segments come only from the active CLV scoring
/// run; while ML is off or no completed run matches the active CLV model the reader returns no summaries, members or
/// segments. A score stored without a segment label is classified against the run's whole-run CLV value cutoff.
/// </summary>
public sealed class InsightsClvSegmentReader(
    InsightsDbContext dbContext,
    IOptions<InsightsClvSegmentOptions> options) : IClvSegmentReader
{
    public async Task<IReadOnlyDictionary<Guid, ContactClvSummary>> ReadSummariesAsync(
        IReadOnlyCollection<Guid> contactIds,
        CancellationToken cancellationToken)
    {
        var ids = contactIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, ContactClvSummary>();
        }

        var activeRunId = await ActiveScoringRuns.FindActiveRunIdAsync(dbContext, ScoreKinds.Clv, cancellationToken);
        if (activeRunId is null)
        {
            return new Dictionary<Guid, ContactClvSummary>();
        }

        var rows = await ReadRunRowsAsync(activeRunId.Value, ids, cancellationToken);
        if (rows.Count == 0)
        {
            return new Dictionary<Guid, ContactClvSummary>();
        }

        var cutoff = rows.Any(row => ReadPayload(row.Payload).Segment is null)
            ? await ReadRunCutoffAsync(activeRunId.Value, cancellationToken)
            : 0m;
        var summaries = new Dictionary<Guid, ContactClvSummary>(rows.Count);
        foreach (var row in rows)
        {
            var payload = ReadPayload(row.Payload);
            var segment = payload.Segment ?? ClvSegmentClassifier.Classify(
                row.Value,
                payload.PAlive ?? 0m,
                cutoff,
                options.Value.AliveThreshold);
            summaries[row.ContactId] = new ContactClvSummary(segment, row.Value, payload.PAlive, row.ModelVersion);
        }

        return summaries;
    }

    public async Task<ClvSegmentMembers> ReadMemberIdsAsync(
        string clvSegment,
        int maximum,
        IReadOnlyCollection<Guid>? visibleOwnerUserIds,
        CancellationToken cancellationToken)
    {
        var activeRunId = await ActiveScoringRuns.FindActiveRunIdAsync(dbContext, ScoreKinds.Clv, cancellationToken);
        if (activeRunId is not { } runId)
        {
            return new ClvSegmentMembers([], Truncated: false);
        }

        var hasUnstamped = await dbContext.Scores.AsNoTracking()
            .AnyAsync(
                score => score.ScoringRunId == runId
                    && score.ScoreKind == ScoreKinds.Clv
                    && !EF.Functions.JsonExists(score.Payload, ScorePayloadKeys.Segment),
                cancellationToken);
        if (hasUnstamped)
        {
            return await ReadUnstampedMemberIdsAsync(runId, clvSegment, maximum, visibleOwnerUserIds, cancellationToken);
        }

        var segmentFilterJson = JsonSerializer.Serialize(
            new Dictionary<string, string> { [ScorePayloadKeys.Segment] = clvSegment });
        var stamped = dbContext.Scores.AsNoTracking()
            .Where(score => score.ScoringRunId == runId
                && score.ScoreKind == ScoreKinds.Clv
                && EF.Functions.JsonContains(score.Payload, segmentFilterJson));

        if (visibleOwnerUserIds is not null)
        {
            var owners = visibleOwnerUserIds.Distinct().ToList();
            if (owners.Count == 0)
            {
                return new ClvSegmentMembers([], Truncated: false);
            }

            var day = await DailyRunStamps.LatestRfmDayAsync(dbContext, cancellationToken);
            if (day is null)
            {
                return new ClvSegmentMembers([], Truncated: false);
            }

            var dayValue = day.Value;
            var scoped = from score in stamped
                         join snapshot in dbContext.RfmSnapshots.AsNoTracking()
                             on score.ContactId equals snapshot.ContactId
                         where snapshot.AsOf == dayValue
                             && snapshot.OwnerUserId != null
                             && owners.Contains(snapshot.OwnerUserId.Value)
                         select score.ContactId;
            var ownedIds = await scoped
                .OrderBy(contactId => contactId)
                .Take(maximum + 1)
                .ToListAsync(cancellationToken);
            return new ClvSegmentMembers(ownedIds.Take(maximum).ToArray(), ownedIds.Count > maximum);
        }

        var memberIds = await stamped
            .OrderBy(score => score.ContactId)
            .Select(score => score.ContactId)
            .Take(maximum + 1)
            .ToListAsync(cancellationToken);
        return new ClvSegmentMembers(memberIds.Take(maximum).ToArray(), memberIds.Count > maximum);
    }

    public async Task<IReadOnlyDictionary<Guid, string>> ReadSegmentsForBatchAsync(
        IReadOnlyList<Guid> contactIds,
        Guid? scoringRunId,
        CancellationToken cancellationToken)
    {
        if (scoringRunId is null)
        {
            return new Dictionary<Guid, string>();
        }

        var ids = contactIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        var rows = await ReadRunRowsAsync(scoringRunId.Value, ids, cancellationToken);
        if (rows.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        var cutoff = rows.Any(row => ReadPayload(row.Payload).Segment is null)
            ? await ReadRunCutoffAsync(scoringRunId.Value, cancellationToken)
            : 0m;
        var segments = new Dictionary<Guid, string>(rows.Count);
        foreach (var row in rows)
        {
            var payload = ReadPayload(row.Payload);
            var segment = payload.Segment ?? ClvSegmentClassifier.Classify(
                row.Value,
                payload.PAlive ?? 0m,
                cutoff,
                options.Value.AliveThreshold);
            segments[row.ContactId] = segment;
        }

        return segments;
    }

    private async Task<ClvSegmentMembers> ReadUnstampedMemberIdsAsync(
        Guid runId,
        string clvSegment,
        int maximum,
        IReadOnlyCollection<Guid>? visibleOwnerUserIds,
        CancellationToken cancellationToken)
    {
        HashSet<Guid>? visibleContacts = null;
        if (visibleOwnerUserIds is not null)
        {
            var owners = visibleOwnerUserIds.Distinct().ToList();
            if (owners.Count == 0)
            {
                return new ClvSegmentMembers([], Truncated: false);
            }

            var day = await DailyRunStamps.LatestRfmDayAsync(dbContext, cancellationToken);
            if (day is null)
            {
                return new ClvSegmentMembers([], Truncated: false);
            }

            var dayValue = day.Value;
            var owned = await dbContext.RfmSnapshots.AsNoTracking()
                .Where(snapshot => snapshot.AsOf == dayValue
                    && snapshot.OwnerUserId != null
                    && owners.Contains(snapshot.OwnerUserId.Value))
                .Select(snapshot => snapshot.ContactId)
                .ToListAsync(cancellationToken);
            if (owned.Count == 0)
            {
                return new ClvSegmentMembers([], Truncated: false);
            }

            visibleContacts = owned.ToHashSet();
        }

        var rows = await ReadRunRowsAsync(runId, ids: null, cancellationToken);
        if (rows.Count == 0)
        {
            return new ClvSegmentMembers([], Truncated: false);
        }

        var cutoff = rows.Any(row => ReadPayload(row.Payload).Segment is null)
            ? await ReadRunCutoffAsync(runId, cancellationToken)
            : 0m;
        var matching = new List<Guid>();
        foreach (var row in rows)
        {
            if (visibleContacts is not null && !visibleContacts.Contains(row.ContactId))
            {
                continue;
            }

            var payload = ReadPayload(row.Payload);
            var segment = payload.Segment ?? ClvSegmentClassifier.Classify(
                row.Value,
                payload.PAlive ?? 0m,
                cutoff,
                options.Value.AliveThreshold);
            if (string.Equals(segment, clvSegment, StringComparison.Ordinal))
            {
                matching.Add(row.ContactId);
            }
        }

        matching.Sort();
        var truncated = matching.Count > maximum;
        return new ClvSegmentMembers(matching.Take(maximum).ToArray(), truncated);
    }

    private Task<List<ClvScoreRow>> ReadRunRowsAsync(Guid runId, IReadOnlyList<Guid>? ids, CancellationToken cancellationToken)
    {
        var idList = ids?.ToList();
        var query = dbContext.Scores.AsNoTracking()
            .Where(score => score.ScoringRunId == runId && score.ScoreKind == ScoreKinds.Clv);
        if (idList is not null)
        {
            query = query.Where(score => idList.Contains(score.ContactId));
        }

        return query
            .Select(score => new ClvScoreRow(score.ContactId, score.Value, score.Payload, score.ModelVersion))
            .ToListAsync(cancellationToken);
    }

    private Task<decimal> ReadRunCutoffAsync(Guid runId, CancellationToken cancellationToken)
    {
        var query = dbContext.Scores.AsNoTracking()
            .Where(score => score.ScoringRunId == runId && score.ScoreKind == ScoreKinds.Clv)
            .Select(score => score.Value);
        return ReadCutoffFromQueryAsync(query, cancellationToken);
    }

    private async Task<decimal> ReadCutoffFromQueryAsync(IQueryable<decimal> query, CancellationToken cancellationToken)
    {
        var values = await query.ToListAsync(cancellationToken);
        return ClvSegmentClassifier.ComputeCutoff(values, options.Value.HighValueQuantile);
    }

    private static (string? Segment, decimal? PAlive) ReadPayload(string payload)
    {
        using var document = JsonDocument.Parse(payload);
        var root = document.RootElement;
        string? segment = null;
        if (root.TryGetProperty(ScorePayloadKeys.Segment, out var segmentValue) && segmentValue.ValueKind == JsonValueKind.String)
        {
            segment = segmentValue.GetString();
        }

        decimal? pAlive = null;
        if (root.TryGetProperty(ScorePayloadKeys.PAlive, out var aliveValue)
            && aliveValue.ValueKind == JsonValueKind.Number
            && aliveValue.TryGetDecimal(out var alive))
        {
            pAlive = alive;
        }

        return (segment, pAlive);
    }

    private sealed record ClvScoreRow(Guid ContactId, decimal Value, string Payload, string ModelVersion);
}
