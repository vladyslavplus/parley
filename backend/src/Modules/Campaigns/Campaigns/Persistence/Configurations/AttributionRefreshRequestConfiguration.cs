using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Parley.Campaigns.Domain.Attribution;

namespace Parley.Campaigns.Persistence.Configurations;

/// <summary>Mapping of <see cref="AttributionRefreshRequest"/>: one row per campaign, keyed by the campaign.</summary>
public sealed class AttributionRefreshRequestConfiguration : IEntityTypeConfiguration<AttributionRefreshRequest>
{
    public void Configure(EntityTypeBuilder<AttributionRefreshRequest> builder)
    {
        builder.ToTable(CampaignsSchemaNames.AttributionRefreshRequestsTable);
        builder.HasKey(request => request.CampaignId);
        builder.Property(request => request.CampaignId).ValueGeneratedNever();
        builder.Property(request => request.RequestedAt).HasColumnType("timestamptz");
        builder.Property(request => request.ProcessedAt).HasColumnType("timestamptz");
    }
}
