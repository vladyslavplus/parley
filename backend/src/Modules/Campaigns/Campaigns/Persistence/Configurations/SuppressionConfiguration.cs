using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Parley.Campaigns.Domain.Suppressions;
using Parley.Campaigns.Shared;
using Parley.SharedKernel.Persistence.Conventions;

namespace Parley.Campaigns.Persistence.Configurations;

/// <summary>Mapping of <see cref="Suppression"/>. One suppression per organization and normalized address.</summary>
public sealed class SuppressionConfiguration : IEntityTypeConfiguration<Suppression>
{
    public void Configure(EntityTypeBuilder<Suppression> builder)
    {
        builder.ToTable(CampaignsSchemaNames.SuppressionsTable);
        builder.Property(suppression => suppression.EmailNormalized).HasMaxLength(CampaignsLimits.EmailMaximumLength).IsRequired();
        builder.Property(suppression => suppression.Reason).HasMaxLength(CampaignsLimits.StatusMaximumLength).IsRequired();
        builder.Property(suppression => suppression.SuppressedAt)
            .HasColumnType("timestamptz")
            .HasConversion(CampaignsUtcValueConverters.Required);
        builder.HasTenantUniqueIndex(CampaignsSchemaNames.SuppressionEmailIndex, nameof(Suppression.EmailNormalized));
        builder.HasTenantIndex(CampaignsSchemaNames.SuppressionListIndex, nameof(Suppression.SuppressedAt), nameof(Suppression.Id));
    }
}
