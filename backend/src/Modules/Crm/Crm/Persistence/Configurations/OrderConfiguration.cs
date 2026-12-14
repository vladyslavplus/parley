using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Parley.Crm.Domain.Contacts;
using Parley.Crm.Domain.Orders;
using Parley.Crm.Shared;
using Parley.SharedKernel.Persistence.Conventions;

namespace Parley.Crm.Persistence.Configurations;

/// <summary>Mapping of <see cref="Order"/>: contact history reads, replay-safe source keys and the one cancellation per order.</summary>
public sealed class OrderConfiguration : IEntityTypeConfiguration<Order>
{
    public void Configure(EntityTypeBuilder<Order> builder)
    {
        builder.ToTable(CrmSchemaNames.OrdersTable);
        builder.Property(order => order.ExternalRef).HasMaxLength(CrmLimits.ExternalRefMaximumLength).IsRequired();
        builder.Property(order => order.OrderedAt).HasColumnType("timestamptz").HasConversion(UtcValueConverters.Required);
        builder.Property(order => order.TotalAmount).HasPrecision(CrmLimits.MoneyPrecision, CrmLimits.MoneyScale);
        builder.Property(order => order.Currency).HasColumnType("char(3)").IsRequired();
        builder.Property(order => order.Source).HasMaxLength(CrmLimits.SourceMaximumLength).IsRequired();
        builder.HasOne<Contact>()
            .WithMany()
            .HasForeignKey(order => order.ContactId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(order => order.CancelledOrder)
            .WithOne(order => order.Cancellation)
            .HasForeignKey<Order>(order => order.CancelledOrderId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(order => order.CancelledOrderId)
            .IsUnique()
            .HasDatabaseName(CrmSchemaNames.OrderCancelledIndex);
        builder.HasTenantIndex(CrmSchemaNames.OrderContactIndex, nameof(Order.ContactId), nameof(Order.OrderedAt));
        builder.HasTenantUniqueIndex(CrmSchemaNames.OrderSourceIndex, nameof(Order.Source), nameof(Order.ExternalRef));
    }
}
