using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Parley.Campaigns.Domain.Segments;

namespace Parley.Campaigns.Persistence.Configurations;

/// <summary>Mapping of <see cref="SegmentMember"/>: manual segment membership keyed by organization, segment and contact.</summary>
public sealed class SegmentMemberConfiguration : IEntityTypeConfiguration<SegmentMember>
{
    public void Configure(EntityTypeBuilder<SegmentMember> builder)
    {
        builder.ToTable(CampaignsSchemaNames.SegmentMembersTable);
        builder.HasKey(member => new { member.OrganizationId, member.SegmentId, member.ContactId })
            .HasName(CampaignsSchemaNames.SegmentMemberPrimaryKey);
        builder.Property(member => member.AddedAt)
            .HasColumnType("timestamptz")
            .HasConversion(CampaignsUtcValueConverters.Required);
        builder.HasOne<Segment>()
            .WithMany()
            .HasForeignKey(member => member.SegmentId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(member => new { member.OrganizationId, member.ContactId })
            .HasDatabaseName(CampaignsSchemaNames.SegmentMemberContactIndex);
    }
}
