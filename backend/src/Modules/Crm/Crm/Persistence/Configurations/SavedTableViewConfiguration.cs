using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Parley.Crm.Domain.SavedViews;
using Parley.Crm.Shared;
using Parley.SharedKernel.Persistence.Conventions;

namespace Parley.Crm.Persistence.Configurations;

/// <summary>Mapping of <see cref="SavedTableView"/>: state jsonb plus per-scope unique name indexes.</summary>
public sealed class SavedTableViewConfiguration : IEntityTypeConfiguration<SavedTableView>
{
    public void Configure(EntityTypeBuilder<SavedTableView> builder)
    {
        builder.ToTable(CrmSchemaNames.SavedTableViewsTable);
        builder.Property(view => view.TableKey)
            .HasMaxLength(CrmLimits.SavedViewTableKeyMaximumLength)
            .IsRequired();
        builder.Property(view => view.Name)
            .HasMaxLength(CrmLimits.SavedViewNameMaximumLength)
            .IsRequired();
        builder.Property(view => view.NameNormalized)
            .HasMaxLength(CrmLimits.SavedViewNameMaximumLength)
            .IsRequired();
        builder.Property(view => view.State)
            .HasColumnType("jsonb")
            .HasConversion(SavedTableViewStateJsonConverter.Instance)
            .IsRequired();
        builder.HasTenantIndex(
            CrmSchemaNames.SavedTableViewUserIndex,
            nameof(SavedTableView.TableKey),
            nameof(SavedTableView.UserId));
        builder.HasTenantUniqueIndex(
                CrmSchemaNames.SavedTableViewPrivateNameIndex,
                nameof(SavedTableView.UserId),
                nameof(SavedTableView.TableKey),
                nameof(SavedTableView.NameNormalized))
            .HasFilter(CrmSql.SavedTableViewPrivateFilter);
        builder.HasTenantUniqueIndex(
                CrmSchemaNames.SavedTableViewSharedNameIndex,
                nameof(SavedTableView.TableKey),
                nameof(SavedTableView.NameNormalized))
            .HasFilter(CrmSql.SavedTableViewSharedFilter);
    }
}
