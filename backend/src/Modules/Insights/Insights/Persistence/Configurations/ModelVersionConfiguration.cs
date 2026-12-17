using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Parley.Insights.Domain.Ml;
using Parley.Insights.Shared;

namespace Parley.Insights.Persistence.Configurations;

/// <summary>
/// Mapping of <see cref="ModelVersion"/>: a shared registry, unique on model name and version. The organization column is
/// nullable: null marks a platform model, a value marks a tenant-trained model.
/// </summary>
public sealed class ModelVersionConfiguration : IEntityTypeConfiguration<ModelVersion>
{
    public void Configure(EntityTypeBuilder<ModelVersion> builder)
    {
        builder.ToTable(InsightsSchemaNames.ModelVersionsTable);
        builder.Property(version => version.OrganizationId);
        builder.Property(version => version.ModelName).HasMaxLength(InsightsLimits.VersionMaximumLength).IsRequired();
        builder.Property(version => version.Version).HasMaxLength(InsightsLimits.VersionMaximumLength).IsRequired();
        builder.Property(version => version.Kind).HasMaxLength(InsightsLimits.CodeMaximumLength).IsRequired();
        builder.Property(version => version.Provenance).HasMaxLength(InsightsLimits.CodeMaximumLength).IsRequired();
        builder.Property(version => version.Learner).HasMaxLength(InsightsLimits.LearnerMaximumLength);
        builder.Property(version => version.IsServiceDefault).HasDefaultValue(false);
        builder.Property(version => version.TrainedAt).HasColumnType("timestamptz");
        builder.Property(version => version.SyncedAt).HasColumnType("timestamptz");
        builder.Property(version => version.IsAvailable).HasDefaultValue(true);
        builder.Property(version => version.Metrics).HasColumnType("jsonb");
        builder.Property(version => version.SegmentRules).HasColumnType("jsonb");
        builder.HasIndex(nameof(ModelVersion.ModelName), nameof(ModelVersion.Version))
            .IsUnique()
            .HasDatabaseName(InsightsSchemaNames.ModelVersionNameIndex);
        builder.HasIndex(nameof(ModelVersion.OrganizationId), nameof(ModelVersion.ModelName), nameof(ModelVersion.IsAvailable))
            .HasDatabaseName(InsightsSchemaNames.ModelVersionOrganizationIndex);
    }
}
