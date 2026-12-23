namespace Parley.Campaigns.Domain.Segments;

/// <summary>Manual membership of one contact in one segment. The pair is unique inside the organization.</summary>
public sealed class SegmentMember
{
    public SegmentMember()
    {
    }

    public SegmentMember(Guid organizationId, Guid segmentId, Guid contactId, DateTime addedAt)
    {
        OrganizationId = organizationId;
        SegmentId = segmentId;
        ContactId = contactId;
        AddedAt = addedAt;
    }

    public Guid OrganizationId { get; set; }

    public Guid SegmentId { get; set; }

    public Guid ContactId { get; set; }

    public DateTime AddedAt { get; set; }
}
