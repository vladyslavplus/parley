namespace Parley.Insights.Contracts.Scores;

/// <summary>
/// Resolves the contacts that belong to one or more score segments of the current organization. Membership is read
/// directly from the insights tables so other modules can compile it into their own audience filters without joining
/// across schemas.
/// </summary>
public interface ISegmentScoreMembershipReader
{
    /// <summary>The contacts whose RFM snapshot on <paramref name="rfmDay"/> carries one of <paramref name="segments"/>.</summary>
    Task<IReadOnlyList<Guid>> ReadRfmMemberIdsAsync(
        IReadOnlyList<string> segments,
        DateOnly rfmDay,
        CancellationToken cancellationToken);

    /// <summary>The contacts whose uplift score of <paramref name="scoringRunId"/> carries one of <paramref name="segments"/>.</summary>
    Task<IReadOnlyList<Guid>> ReadUpliftMemberIdsAsync(
        IReadOnlyList<string> segments,
        Guid scoringRunId,
        CancellationToken cancellationToken);

    /// <summary>The contacts whose CLV score of <paramref name="scoringRunId"/> carries one of <paramref name="segments"/>.</summary>
    Task<IReadOnlyList<Guid>> ReadClvMemberIdsAsync(
        IReadOnlyList<string> segments,
        Guid scoringRunId,
        CancellationToken cancellationToken);
}
