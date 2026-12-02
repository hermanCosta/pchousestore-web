using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Configurations;

public sealed class ServiceDepositRecordConfiguration : IEntityTypeConfiguration<ServiceDepositRecord>
{
    public void Configure(EntityTypeBuilder<ServiceDepositRecord> builder)
    {
        builder.ToTable("service_deposit", table =>
        {
            table.HasCheckConstraint(
                "ck_service_deposit_purpose",
                "purpose IN ('PARTS_PREORDER', 'BOOKING_ADVANCE', 'SECURITY', 'OTHER')");
            table.HasCheckConstraint(
                "ck_service_deposit_status",
                "status IN ('OPEN', 'PARTIALLY_FUNDED', 'HELD', 'PARTIALLY_DISPOSED', 'CLOSED')");
            table.HasCheckConstraint(
                "ck_service_deposit_target_amount",
                "target_amount >= 0");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.Id, x.ServiceOrderId })
            .HasName("ak_service_deposit_id_order");

        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.OriginShopId).HasColumnName("origin_shop_id").IsRequired();
        builder.Property(x => x.ShopId).HasColumnName("shop_id").IsRequired();
        builder.Property(x => x.ServiceOrderId).HasColumnName("service_order_id").IsRequired();
        builder.Property(x => x.Purpose).HasColumnName("purpose").HasMaxLength(32).IsRequired();
        builder.Property(x => x.CurrencyCode).HasColumnName("currency_code").HasColumnType("character(3)").HasDefaultValue("EUR").IsRequired();
        builder.Property(x => x.TargetAmount).HasColumnName("target_amount").HasColumnType("numeric(19,2)").IsRequired();
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(24).HasDefaultValue("OPEN").IsRequired();
        builder.Property(x => x.ReviewRequired).HasColumnName("review_required").HasDefaultValue(false).IsRequired();
        builder.Property(x => x.TermsSnapshot).HasColumnName("terms_snapshot").HasColumnType("text");
        builder.Property(x => x.Notes).HasColumnName("notes").HasColumnType("text");
        builder.Property(x => x.CreatedByEmployeeId).HasColumnName("created_by_employee_id").IsRequired();

        builder.HasOne<ServiceOrderRecord>().WithMany()
            .HasForeignKey(x => x.ServiceOrderId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ShopRecord>().WithMany()
            .HasForeignKey(x => x.OriginShopId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ShopRecord>().WithMany()
            .HasForeignKey(x => x.ShopId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<EmployeeRecord>().WithMany()
            .HasForeignKey(x => x.CreatedByEmployeeId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class DepositApplicationRecordConfiguration : IEntityTypeConfiguration<DepositApplicationRecord>
{
    public void Configure(EntityTypeBuilder<DepositApplicationRecord> builder)
    {
        builder.ToTable("deposit_application", table =>
        {
            table.HasCheckConstraint(
                "ck_deposit_application_amount_positive",
                "amount_applied > 0");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.ServiceDepositId).HasColumnName("service_deposit_id").IsRequired();
        builder.Property(x => x.ServiceOrderId).HasColumnName("service_order_id").IsRequired();
        builder.Property(x => x.ServiceOrderItemId).HasColumnName("service_order_item_id");
        builder.Property(x => x.AmountApplied).HasColumnName("amount_applied").HasColumnType("numeric(19,2)").IsRequired();
        builder.Property(x => x.EmployeeId).HasColumnName("employee_id").IsRequired();
        builder.Property(x => x.AppliedAt).HasColumnName("applied_at").HasColumnType("timestamp with time zone").IsRequired();

        builder.HasOne<ServiceDepositRecord>().WithMany()
            .HasForeignKey(x => new { x.ServiceDepositId, x.ServiceOrderId })
            .HasPrincipalKey(x => new { x.Id, x.ServiceOrderId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ServiceOrderRecord>().WithMany()
            .HasForeignKey(x => x.ServiceOrderId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ServiceOrderItemRecord>().WithMany()
            .HasForeignKey(x => new { x.ServiceOrderItemId, x.ServiceOrderId })
            .HasPrincipalKey(x => new { x.Id, x.ServiceOrderId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<EmployeeRecord>().WithMany()
            .HasForeignKey(x => x.EmployeeId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
