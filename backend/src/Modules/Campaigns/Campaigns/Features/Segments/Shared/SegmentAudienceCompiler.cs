using Parley.Campaigns.Contracts.Errors;
using Parley.Campaigns.Domain.Segments;
using Parley.Crm.Contracts.Audience;
using Parley.Insights.Contracts.Scores;
using Parley.SharedKernel.Results;

namespace Parley.Campaigns.Features.Segments.Shared;

/// <summary>
/// Turns a segment definition into the CRM audience filter evaluated in SQL. Resolves the RFM, CLV and uplift segment
/// memberships once per distinct sorted segment set of the tree and places each resolved set in the node whose rules
/// contained the filter, so AND/OR groups keep the exact boolean structure of the definition.
/// </summary>
public sealed class SegmentAudienceCompiler(
    IScoreReader scoreReader,
    ISegmentScoreMembershipReader membershipReader)
{
    private const char MembershipKeySeparator = '\u001f';

    /// <summary>
    /// Checks score availability when requested, resolves the latest RFM day and scoring runs, and compiles the filter.
    /// Returns the stable segment score-unavailable validation code when a needed score kind has no data.
    /// </summary>
    public async Task<Result<CrmAudienceFilter>> CompileAsync(
        SegmentDefinition definition,
        DateTime asOfUtc,
        bool requireScoreAvailability,
        CancellationToken cancellationToken,
        IReadOnlyList<Guid>? manualMemberIds = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (requireScoreAvailability)
        {
            if (SegmentAudienceRules.NeedsRfm(definition)
                && !await scoreReader.HasScoresAsync(ScoreKinds.Rfm, cancellationToken))
            {
                return Result<CrmAudienceFilter>.Failure(Error.Validation(CampaignsErrorCodes.SegmentRfmNotAvailable));
            }

            if (SegmentAudienceRules.NeedsClv(definition)
                && !await scoreReader.HasScoresAsync(ScoreKinds.Clv, cancellationToken))
            {
                return Result<CrmAudienceFilter>.Failure(Error.Validation(CampaignsErrorCodes.SegmentClvNotAvailable));
            }

            if (SegmentAudienceRules.NeedsUplift(definition)
                && !await scoreReader.HasScoresAsync(ScoreKinds.Uplift, cancellationToken))
            {
                return Result<CrmAudienceFilter>.Failure(Error.Validation(CampaignsErrorCodes.SegmentUpliftNotAvailable));
            }
        }

        var rfmDay = SegmentAudienceRules.NeedsRfm(definition)
            ? await scoreReader.ReadLatestRfmDayAsync(cancellationToken)
            : null;
        var clvRunId = SegmentAudienceRules.NeedsClv(definition)
            ? await scoreReader.ReadLatestScoringRunAsync(ScoreKinds.Clv, cancellationToken)
            : null;
        var upliftRunId = SegmentAudienceRules.NeedsUplift(definition)
            ? await scoreReader.ReadLatestScoringRunAsync(ScoreKinds.Uplift, cancellationToken)
            : null;
        var filter = await CompileTreeAsync(
            definition,
            asOfUtc,
            rfmDay,
            clvRunId,
            upliftRunId,
            new Dictionary<string, IReadOnlyList<Guid>>(StringComparer.Ordinal),
            cancellationToken);
        return Result<CrmAudienceFilter>.Success(ApplyManualMembers(definition, filter, manualMemberIds));
    }

    /// <summary>
    /// Compiles the filter against the exact RFM day and scoring runs the caller pinned, so every batch of one frozen
    /// audience reads the same scores. A missing pin for a needed score kind yields an empty membership set.
    /// </summary>
    public async Task<CrmAudienceFilter> CompilePinnedAsync(
        SegmentDefinition definition,
        DateTime asOfUtc,
        DateOnly? rfmDay,
        Guid? clvRunId,
        Guid? upliftRunId,
        CancellationToken cancellationToken,
        IReadOnlyList<Guid>? manualMemberIds = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var filter = await CompileTreeAsync(
            definition,
            asOfUtc,
            rfmDay,
            clvRunId,
            upliftRunId,
            new Dictionary<string, IReadOnlyList<Guid>>(StringComparer.Ordinal),
            cancellationToken);
        return ApplyManualMembers(definition, filter, manualMemberIds);
    }

    /// <summary>
    /// Combines a compiled definition with manually added members: a rule segment matches rules or manual members,
    /// while a segment without rules selects only its manual members instead of every eligible contact.
    /// </summary>
    private static CrmAudienceFilter ApplyManualMembers(
        SegmentDefinition definition,
        CrmAudienceFilter compiled,
        IReadOnlyList<Guid>? manualMemberIds)
    {
        if (manualMemberIds is not { Count: > 0 })
        {
            return compiled;
        }

        if (!SegmentAudienceRules.HasAnyCriterion(definition))
        {
            return new CrmAudienceFilter { IncludedContactIdSets = [manualMemberIds] };
        }

        return new CrmAudienceFilter
        {
            Match = CrmAudienceMatchModes.Any,
            Groups =
            [
                compiled,
                new CrmAudienceFilter { IncludedContactIdSets = [manualMemberIds] },
            ],
        };
    }

    private async Task<CrmAudienceFilter> CompileTreeAsync(
        SegmentDefinition definition,
        DateTime asOfUtc,
        DateOnly? rfmDay,
        Guid? clvRunId,
        Guid? upliftRunId,
        Dictionary<string, IReadOnlyList<Guid>> cache,
        CancellationToken cancellationToken)
    {
        var includedSets = new List<IReadOnlyList<Guid>>();
        if (definition.RfmSegments.Count > 0)
        {
            includedSets.Add(await ResolveMembersAsync(
                ScoreKinds.Rfm,
                definition.RfmSegments,
                rfmDay,
                clvRunId,
                upliftRunId,
                cache,
                cancellationToken));
        }

        if (definition.ClvSegments.Count > 0)
        {
            includedSets.Add(await ResolveMembersAsync(
                ScoreKinds.Clv,
                definition.ClvSegments,
                rfmDay,
                clvRunId,
                upliftRunId,
                cache,
                cancellationToken));
        }

        if (definition.UpliftSegments.Count > 0)
        {
            includedSets.Add(await ResolveMembersAsync(
                ScoreKinds.Uplift,
                definition.UpliftSegments,
                rfmDay,
                clvRunId,
                upliftRunId,
                cache,
                cancellationToken));
        }

        var groups = new List<CrmAudienceFilter>(definition.Groups.Count);
        foreach (var group in definition.Groups)
        {
            groups.Add(await CompileTreeAsync(
                group,
                asOfUtc,
                rfmDay,
                clvRunId,
                upliftRunId,
                cache,
                cancellationToken));
        }

        return new CrmAudienceFilter
        {
            Match = definition.Match,
            OwnerUserIds = definition.OwnerUserIds.ToArray(),
            CountryCodes = definition.CountryCodes.ToArray(),
            TagIds = definition.TagIds.ToArray(),
            LastOrderAtMinUtc = definition.DaysSinceLastOrder is { } days ? asOfUtc.AddDays(-days) : null,
            DealStageIds = definition.DealStageIds.ToArray(),
            CustomFields = definition.CustomFields
                .Select(filter => new CrmCustomFieldFilter(filter.Key, filter.Operator, filter.Value))
                .ToArray(),
            IncludedContactIdSets = includedSets,
            Groups = groups,
        };
    }

    private async Task<IReadOnlyList<Guid>> ResolveMembersAsync(
        string scoreKind,
        IReadOnlyList<string> segments,
        DateOnly? rfmDay,
        Guid? clvRunId,
        Guid? upliftRunId,
        Dictionary<string, IReadOnlyList<Guid>> cache,
        CancellationToken cancellationToken)
    {
        var ordered = segments
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();
        var cacheKey = scoreKind + MembershipKeySeparator + string.Join(MembershipKeySeparator, ordered);
        if (cache.TryGetValue(cacheKey, out var cached))
        {
            return cached;
        }

        IReadOnlyList<Guid> members;
        if (string.Equals(scoreKind, ScoreKinds.Rfm, StringComparison.Ordinal))
        {
            members = rfmDay is { } day
                ? await membershipReader.ReadRfmMemberIdsAsync(ordered, day, cancellationToken)
                : [];
        }
        else if (string.Equals(scoreKind, ScoreKinds.Clv, StringComparison.Ordinal))
        {
            members = clvRunId is { } runId
                ? await membershipReader.ReadClvMemberIdsAsync(ordered, runId, cancellationToken)
                : [];
        }
        else
        {
            members = upliftRunId is { } runId
                ? await membershipReader.ReadUpliftMemberIdsAsync(ordered, runId, cancellationToken)
                : [];
        }

        cache[cacheKey] = members;
        return members;
    }
}
