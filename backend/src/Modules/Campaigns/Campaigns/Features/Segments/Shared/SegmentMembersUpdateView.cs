namespace Parley.Campaigns.Features.Segments.Shared;

/// <summary>Result of adding or removing manual members of one segment.</summary>
/// <param name="SegmentId">Segment identifier.</param>
/// <param name="ChangedCount">Number of memberships added or removed by this call.</param>
/// <param name="TotalMemberCount">Number of manual memberships the segment holds afterwards.</param>
public sealed record SegmentMembersUpdateView(Guid SegmentId, int ChangedCount, int TotalMemberCount);
