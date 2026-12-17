using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Parley.Insights.Domain.Ml;
using Parley.Insights.Shared;

namespace Parley.Insights.Persistence.Configurations;

/// <summary>
/// Mapping of <see cref="ClvRefitRun"/>. One refit may be active per organization: the partial unique index is the guard a
/// racing start hits. The latest-run lookup reads the newest run of an organization by creation instant.
/// </summary>
public sealed class ClvRefitRunConfiguration : IEntityTypeConfiguration<ClvRefitRun>
{
    public void Configure(EntityTypeBuilder<ClvRefitRun> builder)
    {
        builder.ToTable(InsightsSchemaNames.ClvRefitRunsTable);
        builder.Property(run => run.Status).HasMaxLength(InsightsLimits.ClvRefitStatusMaximumLength).IsRequired();
        builder.Property(run => run.ModelVersion).HasMaxLength(InsightsLimits.VersionMaximumLength);
        builder.Property(run => run.ErrorCode).HasMaxLength(InsightsLimits.ErrorCodeMaximumLength);
        builder.Property(run => run.StartedAt).HasColumnType("timestamptz");
        builder.Property(run => run.CompletedAt).HasColumnType("timestamptz");
        builder.HasIndex(run => run.OrganizationId)
            .IsUnique()
            .HasFilter($"status IN ('{ClvRefitRunStatuses.Queued}', '{ClvRefitRunStatuses.Running}')")
            .HasDatabaseName(InsightsSchemaNames.ClvRefitRunActiveIndex);
        builder.HasIndex(run => new { run.OrganizationId, run.CreatedAt })
            .IsDescending(false, true)
            .HasDatabaseName(InsightsSchemaNames.ClvRefitRunLatestIndex);
    }
}
