using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Parley.Campaigns.Domain.Webhooks;
using Parley.Campaigns.Shared;
using Parley.SharedKernel.Persistence.Conventions;

namespace Parley.Campaigns.Persistence.Configurations;

/// <summary>Mapping of <see cref="DeliveryWebhook"/>: one row per organization, behind the tenant query filter.</summary>
public sealed class DeliveryWebhookConfiguration : IEntityTypeConfiguration<DeliveryWebhook>
{
    public void Configure(EntityTypeBuilder<DeliveryWebhook> builder)
    {
        builder.ToTable(CampaignsSchemaNames.DeliveryWebhooksTable);
        builder.Property(webhook => webhook.SigningSecret).HasMaxLength(CampaignsLimits.DeliveryWebhookSecretMaximumLength).IsRequired();
        builder.Property(webhook => webhook.SecretPrefix).HasMaxLength(CampaignsLimits.DeliveryWebhookSecretPrefixMaximumLength).IsRequired();
        builder.Property(webhook => webhook.SecretRotatedAt)
            .HasColumnType("timestamptz")
            .HasConversion(CampaignsUtcValueConverters.Required);
        builder.Property(webhook => webhook.LastReceivedAt)
            .HasColumnType("timestamptz")
            .HasConversion(CampaignsUtcValueConverters.Optional);
        builder.HasTenantUniqueIndex(CampaignsSchemaNames.DeliveryWebhookOrganizationIndex);
    }
}
