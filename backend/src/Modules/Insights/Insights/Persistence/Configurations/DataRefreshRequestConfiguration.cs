using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Parley.Insights.Domain.Refresh;

namespace Parley.Insights.Persistence.Configurations;

/// <summary>Mapping of <see cref="DataRefreshRequest"/>: one row per organization, keyed by the organization.</summary>
public sealed class DataRefreshRequestConfiguration : IEntityTypeConfiguration<DataRefreshRequest>
{
    public void Configure(EntityTypeBuilder<DataRefreshRequest> builder)
    {
        builder.ToTable(InsightsSchemaNames.DataRefreshRequestsTable);
        builder.HasKey(request => request.OrganizationId);
        builder.Property(request => request.OrganizationId).ValueGeneratedNever();
        builder.Property(request => request.RequestedAt).HasColumnType("timestamptz");
        builder.Property(request => request.ProcessedAt).HasColumnType("timestamptz");
    }
}
