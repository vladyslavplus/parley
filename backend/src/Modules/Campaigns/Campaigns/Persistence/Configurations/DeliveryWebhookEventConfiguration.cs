using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Parley.Campaigns.Domain.Webhooks;
using Parley.Campaigns.Shared;
using Parley.SharedKernel.Persistence.Conventions;

namespace Parley.Campaigns.Persistence.Configurations;

/// <summary>Mapping of <see cref="DeliveryWebhookEvent"/>: unique per organization and external event id.</summary>
public sealed class DeliveryWebhookEventConfiguration : IEntityTypeConfiguration<DeliveryWebhookEvent>
{
    public void Configure(EntityTypeBuilder<DeliveryWebhookEvent> builder)
    {
        builder.ToTable(CampaignsSchemaNames.DeliveryWebhookEventsTable);
        builder.Property(row => row.ExternalEventId).HasMaxLength(CampaignsLimits.DeliveryWebhookEventIdMaximumLength).IsRequired();
        builder.Property(row => row.EventType).HasMaxLength(CampaignsLimits.DeliveryWebhookEventTypeMaximumLength).IsRequired();
        builder.Property(row => row.EmailNormalized).HasMaxLength(CampaignsLimits.EmailMaximumLength).IsRequired();
        builder.Property(row => row.ReceivedAt)
            .HasColumnType("timestamptz")
            .HasConversion(CampaignsUtcValueConverters.Required);
        builder.HasTenantUniqueIndex(CampaignsSchemaNames.DeliveryWebhookEventExternalIndex, nameof(DeliveryWebhookEvent.ExternalEventId));
    }
}
