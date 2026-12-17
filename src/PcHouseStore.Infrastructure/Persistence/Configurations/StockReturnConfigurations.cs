using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Configurations;

public sealed class StockReturnRecordConfiguration : IEntityTypeConfiguration<StockReturnRecord>
{
    public void Configure(EntityTypeBuilder<StockReturnRecord> builder)
    {
        builder.ToTable("stock_return", table =>
        {
            table.HasCheckConstraint("ck_stock_return_target_xor", "num_nonnulls(sale_id, service_order_id) = 1");
            table.HasCheckConstraint("ck_stock_return_status", "status IN ('RECEIVED', 'PARTIALLY_DISPOSED', 'DISPOSED')");
            table.HasCheckConstraint("ck_stock_return_notes", "notes IS NULL OR length(btrim(notes)) > 0");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.Id, x.ShopId, x.CompanyId }).HasName("ak_stock_return_scope");
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.ShopId).HasColumnName("shop_id").IsRequired();
        builder.Property(x => x.SaleId).HasColumnName("sale_id");
        builder.Property(x => x.ServiceOrderId).HasColumnName("service_order_id");
        builder.Property(x => x.RefundPaymentTransactionId).HasColumnName("refund_payment_transaction_id");
        builder.Property(x => x.EmployeeId).HasColumnName("employee_id").IsRequired();
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(24).HasDefaultValue("RECEIVED").IsRequired();
        builder.Property(x => x.ReturnedAt).HasColumnName("returned_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.Notes).HasColumnName("notes").HasColumnType("text");
        builder.HasIndex(x => new { x.ShopId, x.ReturnedAt, x.Id }).IsDescending(false, true, true).HasDatabaseName("ix_stock_return_shop_time");
        builder.HasIndex(x => new { x.SaleId, x.ShopId, x.CompanyId }).HasFilter("sale_id IS NOT NULL").HasDatabaseName("ix_stock_return_sale_scope");
        builder.HasIndex(x => new { x.ServiceOrderId, x.ShopId, x.CompanyId }).HasFilter("service_order_id IS NOT NULL").HasDatabaseName("ix_stock_return_order_scope");
        builder.HasIndex(x => new { x.EmployeeId, x.CompanyId }).HasDatabaseName("ix_stock_return_employee_company");
        builder.HasIndex(x => new { x.RefundPaymentTransactionId, x.CompanyId }).HasFilter("refund_payment_transaction_id IS NOT NULL").HasDatabaseName("ix_stock_return_refund_transaction_scope");
        builder.HasOne<SaleRecord>().WithMany().HasForeignKey(x => new { x.SaleId, x.ShopId, x.CompanyId }).HasPrincipalKey(x => new { x.Id, x.ShopId, x.CompanyId }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ServiceOrderRecord>().WithMany().HasForeignKey(x => new { x.ServiceOrderId, x.CompanyId }).HasPrincipalKey(x => new { x.Id, x.CompanyId }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ShopRecord>().WithMany().HasForeignKey(x => new { x.ShopId, x.CompanyId }).HasPrincipalKey(x => new { x.Id, x.CompanyId }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<EmployeeRecord>().WithMany().HasForeignKey(x => new { x.EmployeeId, x.CompanyId }).HasPrincipalKey(x => new { x.Id, x.CompanyId }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<PaymentTransactionRecord>().WithMany().HasForeignKey(x => new { x.RefundPaymentTransactionId, x.CompanyId }).HasPrincipalKey(x => new { x.Id, x.CompanyId }).OnDelete(DeleteBehavior.Restrict);
    }
}
