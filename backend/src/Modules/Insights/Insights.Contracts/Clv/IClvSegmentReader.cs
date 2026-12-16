namespace Parley.Insights.Contracts.Clv;

/// <summary>
/// Read path of the CLV segments of the current organization. Segments come only from the active CLV scoring run; while
/// ML is off or no completed run matches the active CLV model, the reader returns no summaries, members or segments. A
/// stored score without a segment label is classified against the run's whole-run CLV value cutoff.
/// </summary>
public interface IClvSegmentReader
{
    /// <summary>The CLV summary of each listed contact that has a CLV score in the active run. Contacts without one, and every contact while ML is off or the active model has no completed run, are absent.</summary>
    Task<IReadOnlyDictionary<Guid, ContactClvSummary>> ReadSummariesAsync(
        IReadOnlyCollection<Guid> contactIds,
        CancellationToken cancellationToken);

    /// <summary>
    /// The contacts of one CLV segment in the active CLV run, at most <paramref name="maximum"/> of them. When
    /// <paramref name="visibleOwnerUserIds"/> is set, only contacts owned by those users count, so the bound applies to what
    /// the caller can see; null counts every contact of the organization. When more exist,
    /// <see cref="ClvSegmentMembers.Truncated"/> is true and the caller must not treat the list as complete. While ML is
    /// off or the active model has no completed run, the result is empty.
    /// </summary>
    Task<ClvSegmentMembers> ReadMemberIdsAsync(
        string clvSegment,
        int maximum,
        IReadOnlyCollection<Guid>? visibleOwnerUserIds,
        CancellationToken cancellationToken);

    /// <summary>The CLV segment of each listed contact that has a CLV score in the given run; a null run returns no segments.</summary>
    Task<IReadOnlyDictionary<Guid, string>> ReadSegmentsForBatchAsync(
        IReadOnlyList<Guid> contactIds,
        Guid? scoringRunId,
        CancellationToken cancellationToken);
}
