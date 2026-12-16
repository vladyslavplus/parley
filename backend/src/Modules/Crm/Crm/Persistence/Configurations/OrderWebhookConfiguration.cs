using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Parley.Crm.Domain.Webhooks;
using Parley.Crm.Shared;

namespace Parley.Crm.Persistence.Configurations;

/// <summary>Mapping of <see cref="OrderWebhook"/>: one row per organization, behind the tenant query filter.</summary>
public sealed class OrderWebhookConfiguration : IEntityTypeConfiguration<OrderWebhook>
{
    public void Configure(EntityTypeBuilder<OrderWebhook> builder)
    {
        builder.ToTable(CrmSchemaNames.OrderWebhooksTable);
        builder.Property(webhook => webhook.SigningSecret).HasMaxLength(CrmLimits.OrderWebhookSecretMaximumLength).IsRequired();
        builder.Property(webhook => webhook.SecretPrefix).HasMaxLength(CrmLimits.OrderWebhookSecretPrefixMaximumLength).IsRequired();
        builder.Property(webhook => webhook.SecretRotatedAt).HasColumnType("timestamptz").HasConversion(UtcValueConverters.Required);
        builder.Property(webhook => webhook.LastReceivedAt).HasColumnType("timestamptz").HasConversion(UtcValueConverters.Optional);
        builder.HasIndex(webhook => webhook.OrganizationId)
            .IsUnique()
            .HasDatabaseName(CrmSchemaNames.OrderWebhookOrganizationIndex);
    }
}
