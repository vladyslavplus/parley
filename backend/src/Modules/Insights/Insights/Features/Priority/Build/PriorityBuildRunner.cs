using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Parley.Crm.Contracts.Priority;
using Parley.Insights.Contracts.Clv;
using Parley.Insights.Contracts.Scores;
using Parley.Insights.Domain.Priority;
using Parley.Insights.Domain.Rfm;
using Parley.Insights.Features.Daily;
using Parley.Insights.Features.Priority.Shared;
using Parley.Insights.Features.Scoring.Shared;
using Parley.Insights.Options;
using Parley.Insights.Persistence;
using Parley.Insights.Shared;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Insights.Features.Priority.Build;

/// <summary>
/// Builds the priority list of one organization day from the RFM snapshot of that day, the CRM facts of the contacts and,
/// when the ML scores are usable, the uplift and CLV scores. In the ML mode both the RFM segment weight and the ML signal
/// (expected value when any scored contact has a positive contact value, uplift otherwise) are mid-rank percentiles on
/// [0, 1], so uplift and CLV genuinely move rankings. A contact with an uplift score is ranked in the ML mode; a contact
/// without one gets the RFM term of the same scale and keeps the RFM label. A contact the uplift model marks
/// do-not-disturb stays on the list, ranked last, with a caution reason. Streams the snapshot in keyset batches, keeps the
/// best entries of each owner, and replaces the rows of the day in one transaction. A repeated build leaves the same rows.
/// </summary>
public sealed class PriorityBuildRunner(
    InsightsDbContext dbContext,
    ICrmPriorityFactsReader facts,
    IScoreReader scores,
    IClvSegmentReader clvSegmentReader,
    ITenantContext tenantContext,
    IOptions<InsightsPriorityOptions> options,
    TimeProvider timeProvider)
{
    /// <summary>Builds the list of <paramref name="asOf"/> for the current tenant and returns the number of entries written.</summary>
    public async Task<int> RunAsync(DateOnly asOf, CancellationToken cancellationToken)
    {
        var priority = options.Value;
        var instant = timeProvider.GetUtcNow();
        var staleBefore = instant.AddDays(-priority.StaleDealDays);
        var buckets = new PriorityBuckets(priority.ItemsPerOwner);
        var requestedStatus = await PriorityMlStatusResolver.ReadAsync(dbContext, cancellationToken);
        // ML ranks only from the run of the version in use. Its id pins the scores, so older runs' rows never mix in.
        var upliftRunId = requestedStatus == PriorityMlStatus.Ready
            ? await ActiveScoringRuns.FindActiveRunIdAsync(dbContext, ScoreKinds.Uplift, cancellationToken)
            : null;
        var mlMode = upliftRunId is not null;
        Guid? clvRunId = mlMode
            ? await ActiveScoringRuns.FindActiveRunIdAsync(dbContext, ScoreKinds.Clv, cancellationToken)
            : null;
        var mlSetting = mlMode
            ? await dbContext.MlSettings.AsNoTracking()
                .Select(row => new { row.ContactCost, row.DefaultConversionValue })
                .FirstOrDefaultAsync(cancellationToken)
            : null;
        var contactCost = mlSetting?.ContactCost ?? 0m;
        var defaultConversionValue = mlSetting?.DefaultConversionValue;
        var mlOptions = new PriorityMlOptions(
            priority.UpliftWeight,
            priority.RfmWeight,
            priority.UpliftHighThreshold,
            priority.Weights,
            priority.TaskDueBonus,
            priority.StaleDealBonus);

        // The percentile ranks need the whole eligible audience, so the lightweight inputs are collected across the
        // snapshot batches before any contact is scored.
        var collected = new List<PriorityCollectedRow>();
        Guid? afterContactId = null;
        while (true)
        {
            var batch = await ReadInputBatchAsync(asOf, afterContactId, cancellationToken);
            if (batch.Count == 0)
            {
                break;
            }

            var contactIds = batch.Select(row => row.ContactId).ToList();
            var factRows = await facts.ReadBatchAsync(contactIds, instant, staleBefore, cancellationToken);
            var factsByContact = factRows.ToDictionary(row => row.ContactId);
            var upliftByContact = mlMode
                ? await scores.ReadLatestScoresAsync(ScoreKinds.Uplift, contactIds, null, upliftRunId, cancellationToken)
                : new Dictionary<Guid, ContactScore>();
            var clvByContact = clvRunId is not null
                ? await scores.ReadLatestScoresAsync(ScoreKinds.Clv, contactIds, null, clvRunId, cancellationToken)
                : new Dictionary<Guid, ContactScore>();
            var clvSegmentsByContact = clvRunId is not null
                ? await clvSegmentReader.ReadSegmentsForBatchAsync(contactIds, clvRunId, cancellationToken)
                : new Dictionary<Guid, string>();

            foreach (var row in batch)
            {
                var contactFacts = factsByContact.TryGetValue(row.ContactId, out var found)
                    ? new PriorityFacts(found.HasDueTask, found.HasStaleDeal)
                    : new PriorityFacts(false, false);
                var uplift = upliftByContact.TryGetValue(row.ContactId, out var foundUplift) ? foundUplift : null;
                var clvValue = clvByContact.TryGetValue(row.ContactId, out var foundClv) ? foundClv.Value : (decimal?)null;
                var clvSegment = clvSegmentsByContact.TryGetValue(row.ContactId, out var foundSegment)
                    ? foundSegment
                    : foundClv?.Segment;
                collected.Add(new PriorityCollectedRow(row, contactFacts, uplift, clvValue, clvSegment));
            }

            if (batch.Count < InsightsLimits.PriorityBatchSize)
            {
                break;
            }

            afterContactId = batch[^1].ContactId;
        }

        // Only segments with a positive weight enter the RFM percentile: no_orders has no configured weight, so it never
        // shifts the ranks of eligible contacts and its own RFM term stays zero. CRM bonuses can still list it.
        var rfmInputs = collected
            .Select(item => (item.Row.ContactId, Weight: SegmentWeight(priority.Weights, item.Row.Segment)))
            .Where(entry => entry.Weight > 0m)
            .Select(entry => (entry.ContactId, Value: entry.Weight))
            .ToList();
        var rfmNorms = RankNormalizer.Normalize(rfmInputs);
        var expectedValues = new Dictionary<Guid, decimal>();
        var mlNorms = new Dictionary<Guid, decimal>();
        if (mlMode)
        {
            var scoredNonCaution = new List<(Guid ContactId, decimal Uplift, decimal ExpectedValue)>();
            foreach (var item in collected)
            {
                if (item.Uplift is not { } uplift)
                {
                    continue;
                }

                var averageOrderValue = RfmSnapshot.AverageOrderValue(item.Row.Frequency, item.Row.Monetary);
                var expected = ExpectedContactValue.Compute(
                    uplift.Value,
                    item.ClvValue,
                    defaultConversionValue,
                    averageOrderValue,
                    contactCost);
                expectedValues[item.Row.ContactId] = expected;
                if (uplift.Segment != PriorityUpliftSegments.DoNotDisturb)
                {
                    scoredNonCaution.Add((item.Row.ContactId, uplift.Value, expected));
                }
            }

            var hasPositiveContactValue = collected.Any(item =>
            {
                if (item.Uplift is null || item.Uplift.Segment == PriorityUpliftSegments.DoNotDisturb)
                {
                    return false;
                }

                var averageOrderValue = RfmSnapshot.AverageOrderValue(item.Row.Frequency, item.Row.Monetary);
                return ExpectedContactValue.ResolveContactValue(item.ClvValue, defaultConversionValue, averageOrderValue) > 0m;
            });
            var signal = scoredNonCaution
                .Select(entry => (entry.ContactId, Value: hasPositiveContactValue ? entry.ExpectedValue : entry.Uplift))
                .ToList();
            mlNorms = RankNormalizer.Normalize(signal);
        }

        foreach (var item in collected)
        {
            var row = item.Row;
            var tiers = row.RTier is { } recency && row.FTier is { } frequency && row.MTier is { } monetary
                ? new RfmTiers(recency, frequency, monetary)
                : (RfmTiers?)null;
            var rfmNorm = rfmNorms.TryGetValue(row.ContactId, out var normalizedRfm) ? normalizedRfm : 0m;

            if (mlMode)
            {
                if (item.Uplift is { } uplift)
                {
                    var expected = expectedValues.GetValueOrDefault(row.ContactId);
                    var mlNorm = mlNorms.TryGetValue(row.ContactId, out var normalizedMl) ? normalizedMl : 0m;
                    var mlScore = PriorityRules.ScoreMl(
                        row.Segment,
                        tiers,
                        item.Facts,
                        uplift.Value,
                        uplift.Segment ?? string.Empty,
                        rfmNorm,
                        mlNorm,
                        expected,
                        item.ClvValue,
                        mlOptions);
                    AddIfRankable(
                        buckets,
                        row,
                        mlScore,
                        PriorityModes.Ml,
                        uplift.Value,
                        uplift.Segment,
                        expected,
                        item.ClvValue,
                        item.ClvSegment);
                    continue;
                }

                // The RFM term of the same scale: a contact without an uplift score never outranks a scored one by mode.
                var unscored = PriorityRules.ScoreMl(
                    row.Segment,
                    tiers,
                    item.Facts,
                    0m,
                    string.Empty,
                    rfmNorm,
                    0m,
                    null,
                    item.ClvValue,
                    mlOptions);
                AddIfRankable(
                    buckets,
                    row,
                    unscored,
                    PriorityModes.Rfm,
                    clvValue: item.ClvValue,
                    clvSegment: item.ClvSegment);
                continue;
            }

            var score = PriorityRules.Score(
                row.Segment,
                tiers,
                item.Facts,
                priority.Weights,
                priority.TaskDueBonus,
                priority.StaleDealBonus);
            AddIfRankable(buckets, row, score, PriorityModes.Rfm);
        }

        var organizationId = tenantContext.OrganizationId;
        var items = buckets.Ranked()
            .Select(entry => new PriorityItem
            {
                OrganizationId = organizationId,
                AsOf = asOf,
                OwnerUserId = entry.Candidate.OwnerUserId,
                ContactId = entry.Candidate.ContactId,
                Rank = entry.Rank,
                Mode = entry.Candidate.Mode,
                PriorityValue = entry.Candidate.Value,
                ReasonCodes = entry.Candidate.ReasonCodes.ToArray(),
                SuggestedAction = entry.Candidate.SuggestedAction,
                Segment = entry.Candidate.Segment,
                UpliftValue = entry.Candidate.UpliftValue,
                UpliftSegment = entry.Candidate.UpliftSegment,
                ExpectedValue = entry.Candidate.ExpectedValue,
                ClvValue = entry.Candidate.ClvValue,
                ClvSegment = entry.Candidate.ClvSegment,
            })
            .ToList();

        // The stamp describes the rows written, so a reader never sees a mode the rows do not carry. ML is reported only when
        // at least one row is ranked by uplift; an ML-ready switch with no uplift-ranked row reports no scores.
        var rowsMode = items.Any(item => item.Mode == PriorityModes.Ml) ? PriorityModes.Ml : PriorityModes.Rfm;
        var mlStatus = rowsMode == PriorityModes.Ml
            ? PriorityMlStatus.Ready
            : requestedStatus == PriorityMlStatus.Ready ? PriorityMlStatus.NoScores : requestedStatus;

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        await dbContext.PriorityItems.IgnoreQueryFilters()
            .Where(item => item.OrganizationId == organizationId && item.AsOf == asOf)
            .ExecuteDeleteAsync(cancellationToken);
        for (var offset = 0; offset < items.Count; offset += InsightsLimits.PriorityWriteBatchSize)
        {
            dbContext.PriorityItems.AddRange(items.Skip(offset).Take(InsightsLimits.PriorityWriteBatchSize));
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);

        // Only now the list is complete: readers take the priority list of a day once this stamp is set.
        await DailyRunStamps.MarkPriorityCompletedAsync(
            dbContext,
            organizationId,
            asOf,
            timeProvider.GetUtcNow().UtcDateTime,
            rowsMode,
            mlStatus,
            cancellationToken);
        return items.Count;
    }

    private static decimal SegmentWeight(IReadOnlyDictionary<string, decimal> weights, string segment) =>
        weights.TryGetValue(segment, out var weight) ? weight : 0m;

    /// <summary>
    /// Adds a candidate when it ranks: a positive value, or a do-not-disturb caution that the list keeps at the bottom so the
    /// user sees why the contact should not be contacted now.
    /// </summary>
    private static void AddIfRankable(
        PriorityBuckets buckets,
        PriorityInputRow row,
        PriorityScore score,
        string mode,
        decimal? upliftValue = null,
        string? upliftSegment = null,
        decimal? expectedValue = null,
        decimal? clvValue = null,
        string? clvSegment = null)
    {
        if (score.Value <= 0 && !score.ReasonCodes.Contains(PriorityReasons.DoNotDisturb))
        {
            return;
        }

        buckets.Add(new PriorityCandidate(
            row.ContactId,
            row.OwnerUserId,
            row.Segment,
            score.Value,
            score.ReasonCodes,
            score.SuggestedAction,
            mode,
            upliftValue,
            upliftSegment,
            expectedValue,
            clvValue,
            clvSegment));
    }

    private async Task<List<PriorityInputRow>> ReadInputBatchAsync(DateOnly asOf, Guid? afterContactId, CancellationToken cancellationToken)
    {
        var snapshots = dbContext.RfmSnapshots.AsNoTracking().Where(snapshot => snapshot.AsOf == asOf);
        if (afterContactId is { } after)
        {
            snapshots = snapshots.Where(snapshot => snapshot.ContactId > after);
        }

        return await snapshots
            .OrderBy(snapshot => snapshot.ContactId)
            .Take(InsightsLimits.PriorityBatchSize)
            .Select(snapshot => new PriorityInputRow(
                snapshot.ContactId,
                snapshot.OwnerUserId,
                snapshot.Segment,
                snapshot.RTier,
                snapshot.FTier,
                snapshot.MTier,
                snapshot.Frequency,
                snapshot.Monetary))
            .ToListAsync(cancellationToken);
    }
}
