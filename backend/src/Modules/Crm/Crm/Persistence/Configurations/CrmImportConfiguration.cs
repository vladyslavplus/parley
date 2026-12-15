using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Parley.Crm.Domain.Imports;
using Parley.Crm.Shared;
using Parley.SharedKernel.Persistence.Conventions;

namespace Parley.Crm.Persistence.Configurations;

/// <summary>Mapping of <see cref="CrmImport"/>: requester polling index and expiry sweep index.</summary>
public sealed class CrmImportConfiguration : IEntityTypeConfiguration<CrmImport>
{
    public void Configure(EntityTypeBuilder<CrmImport> builder)
    {
        builder.ToTable(CrmSchemaNames.CrmImportsTable);
        builder.Property(import => import.Kind).HasMaxLength(CrmLimits.ImportKindMaximumLength).IsRequired();
        builder.Property(import => import.Status).HasMaxLength(CrmLimits.ImportStatusMaximumLength).IsRequired();
        builder.Property(import => import.DuplicateMode).HasMaxLength(CrmLimits.ImportDuplicateModeMaximumLength).IsRequired();
        builder.Property(import => import.Delimiter).HasMaxLength(CrmLimits.ImportDelimiterMaximumLength).IsRequired();
        builder.Property(import => import.Culture).HasMaxLength(CrmLimits.ImportCultureMaximumLength).IsRequired();
        builder.Property(import => import.ColumnMappingJson).HasColumnType("jsonb").IsRequired();
        builder.Property(import => import.SourceFileName).HasMaxLength(CrmLimits.ImportFileNameMaximumLength).IsRequired();
        builder.Property(import => import.ErrorReportFileName).HasMaxLength(CrmLimits.ImportFileNameMaximumLength);
        builder.Property(import => import.ErrorCode).HasMaxLength(CrmLimits.ImportErrorCodeMaximumLength);
        builder.Property(import => import.CompletedAt).HasColumnType("timestamptz").HasConversion(UtcValueConverters.Optional);
        builder.Property(import => import.ExpiresAt).HasColumnType("timestamptz").HasConversion(UtcValueConverters.Required);
        builder.HasTenantIndex(
            CrmSchemaNames.CrmImportRequesterIndex,
            nameof(CrmImport.RequestedByUserId),
            nameof(CrmImport.CreatedAt));
        builder.HasIndex(import => import.ExpiresAt).HasDatabaseName(CrmSchemaNames.CrmImportExpiresIndex);
    }
}
