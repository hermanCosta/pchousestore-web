using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Configurations;

public sealed class PaymentMethodRecordConfiguration : IEntityTypeConfiguration<PaymentMethodRecord>
{
    public void Configure(EntityTypeBuilder<PaymentMethodRecord> builder)
    {
        builder.ToTable("payment_method", table =>
        {
            table.HasCheckConstraint("ck_payment_method_code", "code IN ('CASH', 'CARD')");
            table.HasCheckConstraint("ck_payment_method_family", "family IN ('CASH', 'CARD')");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.Code).HasColumnName("code").HasMaxLength(16).IsRequired();
        builder.Property(x => x.Family).HasColumnName("family").HasMaxLength(16).IsRequired();
        builder.Property(x => x.DisplayName).HasColumnName("display_name").HasMaxLength(80).IsRequired();
        builder.Property(x => x.RequiresReference).HasColumnName("requires_reference").IsRequired();
        builder.Property(x => x.AffectsDrawer).HasColumnName("affects_drawer").IsRequired();
        builder.Property(x => x.IsActive).HasColumnName("is_active").HasDefaultValue(true).IsRequired();

        builder.HasIndex(x => x.Code).IsUnique().HasDatabaseName("uq_payment_method_code");
        builder.HasIndex(x => new { x.IsActive, x.Code }).HasDatabaseName("ix_payment_method_active_code");
    }
}

public sealed class ShopPaymentMethodRecordConfiguration : IEntityTypeConfiguration<ShopPaymentMethodRecord>
{
    public void Configure(EntityTypeBuilder<ShopPaymentMethodRecord> builder)
    {
        builder.ToTable("shop_payment_method", table =>
            table.HasCheckConstraint(
                "ck_shop_payment_method_provider_reference",
                "provider_config_ref IS NULL OR length(btrim(provider_config_ref)) > 0"));

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.ShopId).HasColumnName("shop_id").IsRequired();
        builder.Property(x => x.PaymentMethodId).HasColumnName("payment_method_id").IsRequired();
        builder.Property(x => x.Enabled).HasColumnName("enabled").IsRequired();
        builder.Property(x => x.ProviderConfigRef).HasColumnName("provider_config_ref").HasMaxLength(200);

        builder.HasIndex(x => new { x.ShopId, x.PaymentMethodId })
            .IsUnique()
            .HasDatabaseName("uq_shop_payment_method_shop_method");
        builder.HasIndex(x => new { x.ShopId, x.Enabled })
            .HasDatabaseName("ix_shop_payment_method_shop_enabled");

        builder.HasOne<ShopRecord>().WithMany()
            .HasForeignKey(x => x.ShopId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<PaymentMethodRecord>().WithMany()
            .HasForeignKey(x => x.PaymentMethodId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
