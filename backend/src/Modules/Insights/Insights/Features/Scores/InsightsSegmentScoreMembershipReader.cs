using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using Parley.Insights.Contracts.Scores;
using Parley.Insights.Domain.Ml;
using Parley.Insights.Options;
using Parley.Insights.Persistence;

namespace Parley.Insights.Features.Scores;

/// <summary>
/// Reads the full member list of one score segment set of the current organization. Stamped score payloads are selected
/// in SQL; a CLV run that still holds scores without a segment label falls back to classifying the run's scores against
/// the whole-run value cutoff, the same rule the CLV segment reader applies.
/// </summary>
public sealed class InsightsSegmentScoreMembershipReader(
    InsightsDbContext dbContext,
    IOptions<InsightsClvSegmentOptions> options) : ISegmentScoreMembershipReader
{
    private const string OrganizationParameter = "org";

    private const string RunParameter = "run";

    private const string KindParameter = "kind";

    private const string SegmentsParameter = "segments";

    private static readonly string Scores = "\"" + InsightsSchemaNames.Schema + "\".\"" + InsightsSchemaNames.ScoresTable + "\"";

    private static readonly string StampedMembersSql =
        "SELECT s.\"contact_id\" AS \"Value\" FROM " + Scores + " s "
        + "WHERE s.\"organization_id\" = @" + OrganizationParameter + " "
        + "AND s.\"scoring_run_id\" = @" + RunParameter + " "
        + "AND s.\"score_kind\" = @" + KindParameter + " "
        + "AND (s.\"payload\" ->> '" + ScorePayloadKeys.Segment + "') = ANY(@" + SegmentsParameter + ")";

    public async Task<IReadOnlyList<Guid>> ReadRfmMemberIdsAsync(
        IReadOnlyList<string> segments,
        DateOnly rfmDay,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(segments);
        if (segments.Count == 0)
        {
            return [];
        }

        var wanted = segments.Distinct(StringComparer.Ordinal).ToList();
        return await dbContext.RfmSnapshots.AsNoTracking()
            .Where(snapshot => snapshot.AsOf == rfmDay && wanted.Contains(snapshot.Segment))
            .Select(snapshot => snapshot.ContactId)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Guid>> ReadUpliftMemberIdsAsync(
        IReadOnlyList<string> segments,
        Guid scoringRunId,
        CancellationToken cancellationToken) =>
        await ReadStampedMemberIdsAsync(ScoreKinds.Uplift, segments, scoringRunId, cancellationToken);

    public async Task<IReadOnlyList<Guid>> ReadClvMemberIdsAsync(
        IReadOnlyList<string> segments,
        Guid scoringRunId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(segments);
        if (segments.Count == 0)
        {
            return [];
        }

        var hasUnstamped = await dbContext.Scores.AsNoTracking()
            .AnyAsync(
                score => score.ScoringRunId == scoringRunId
                    && score.ScoreKind == ScoreKinds.Clv
                    && !EF.Functions.JsonExists(score.Payload, ScorePayloadKeys.Segment),
                cancellationToken);
        if (hasUnstamped)
        {
            return await ReadUnstampedClvMemberIdsAsync(scoringRunId, segments, cancellationToken);
        }

        return await ReadStampedMemberIdsAsync(ScoreKinds.Clv, segments, scoringRunId, cancellationToken);
    }

    private async Task<List<Guid>> ReadStampedMemberIdsAsync(
        string scoreKind,
        IReadOnlyList<string> segments,
        Guid scoringRunId,
        CancellationToken cancellationToken)
    {
        if (segments.Count == 0)
        {
            return [];
        }

        var parameters = new NpgsqlParameter[]
        {
            new(OrganizationParameter, NpgsqlDbType.Uuid) { Value = dbContext.TenantContext.OrganizationId },
            new(RunParameter, NpgsqlDbType.Uuid) { Value = scoringRunId },
            new(KindParameter, NpgsqlDbType.Text) { Value = scoreKind },
            new(SegmentsParameter, NpgsqlDbType.Array | NpgsqlDbType.Text)
            {
                Value = segments.Distinct(StringComparer.Ordinal).ToArray(),
            },
        };
        var connection = (NpgsqlConnection)dbContext.Database.GetDbConnection();
        var opened = connection.State != ConnectionState.Open;
        if (opened)
        {
            await connection.OpenAsync(cancellationToken);
        }

        try
        {
            var transaction = (NpgsqlTransaction?)dbContext.Database.CurrentTransaction?.GetDbTransaction();
            await using var command = new NpgsqlCommand(StampedMembersSql, connection, transaction);
            foreach (var parameter in parameters)
            {
                command.Parameters.Add(parameter);
            }

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            var members = new List<Guid>();
            while (await reader.ReadAsync(cancellationToken))
            {
                members.Add(reader.GetGuid(0));
            }

            return members;
        }
        finally
        {
            if (opened)
            {
                await connection.CloseAsync();
            }
        }
    }

    private async Task<IReadOnlyList<Guid>> ReadUnstampedClvMemberIdsAsync(
        Guid scoringRunId,
        IReadOnlyList<string> segments,
        CancellationToken cancellationToken)
    {
        var rows = await dbContext.Scores.AsNoTracking()
            .Where(score => score.ScoringRunId == scoringRunId && score.ScoreKind == ScoreKinds.Clv)
            .Select(score => new { score.ContactId, score.Value, score.Payload })
            .ToListAsync(cancellationToken);
        if (rows.Count == 0)
        {
            return [];
        }

        var parsed = rows.Select(row => (row.ContactId, row.Value, Payload: ReadPayload(row.Payload))).ToList();
        var cutoff = parsed.Any(row => row.Payload.Segment is null)
            ? ClvSegmentClassifier.ComputeCutoff(rows.Select(row => row.Value).ToList(), options.Value.HighValueQuantile)
            : 0m;
        var wanted = segments.ToHashSet(StringComparer.Ordinal);
        var matching = new List<Guid>();
        foreach (var row in parsed)
        {
            var segment = row.Payload.Segment ?? ClvSegmentClassifier.Classify(
                row.Value,
                row.Payload.PAlive ?? 0m,
                cutoff,
                options.Value.AliveThreshold);
            if (wanted.Contains(segment))
            {
                matching.Add(row.ContactId);
            }
        }

        matching.Sort();
        return matching;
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
}
