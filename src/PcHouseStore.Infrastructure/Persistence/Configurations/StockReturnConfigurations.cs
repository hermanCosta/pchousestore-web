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

public sealed class StockReturnLineRecordConfiguration : IEntityTypeConfiguration<StockReturnLineRecord>
{
    public void Configure(EntityTypeBuilder<StockReturnLineRecord> builder)
    {
        builder.ToTable("stock_return_line", table =>
        {
            table.HasCheckConstraint("ck_stock_return_line_source_xor",
                "num_nonnulls(sale_item_id, service_order_item_id) = 1");
            table.HasCheckConstraint("ck_stock_return_line_product_source", "source_item_type = 'PRODUCT'");
            table.HasCheckConstraint("ck_stock_return_line_quantity", "quantity_received > 0");
            table.HasCheckConstraint("ck_stock_return_line_inspection",
                "(inspection_status = 'PENDING_INSPECTION' AND disposition IS NULL AND inspected_by_employee_id IS NULL AND inspected_at IS NULL) OR " +
                "(inspection_status = 'INSPECTED' AND disposition IN ('RESTOCK', 'QUARANTINE', 'DISPOSE') AND inspected_by_employee_id IS NOT NULL AND inspected_at IS NOT NULL)");
            table.HasCheckConstraint("ck_stock_return_line_notes", "notes IS NULL OR length(btrim(notes)) > 0");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.Id, x.ShopId, x.CompanyId, x.ProductCatalogItemId }).HasName("ak_stock_return_line_scope_product");
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.ShopId).HasColumnName("shop_id").IsRequired();
        builder.Property(x => x.StockReturnId).HasColumnName("stock_return_id").IsRequired();
        builder.Property(x => x.SaleId).HasColumnName("sale_id");
        builder.Property(x => x.ServiceOrderId).HasColumnName("service_order_id");
        builder.Property(x => x.SaleItemId).HasColumnName("sale_item_id");
        builder.Property(x => x.ServiceOrderItemId).HasColumnName("service_order_item_id");
        builder.Property(x => x.ProductCatalogItemId).HasColumnName("product_catalog_item_id").IsRequired();
        builder.Property(x => x.SourceItemType).HasColumnName("source_item_type").HasMaxLength(16).IsRequired();
        builder.Property(x => x.QuantityReceived).HasColumnName("quantity_received").HasColumnType("integer").IsRequired();
        builder.Property(x => x.InspectionStatus).HasColumnName("inspection_status").HasMaxLength(24).HasDefaultValue("PENDING_INSPECTION").IsRequired();
        builder.Property(x => x.Disposition).HasColumnName("disposition").HasMaxLength(16);
        builder.Property(x => x.InspectedByEmployeeId).HasColumnName("inspected_by_employee_id");
        builder.Property(x => x.InspectedAt).HasColumnName("inspected_at").HasColumnType("timestamp with time zone");
        builder.Property(x => x.Notes).HasColumnName("notes").HasColumnType("text");

        builder.HasIndex(x => new { x.StockReturnId, x.ShopId, x.CompanyId })
            .HasDatabaseName("ix_stock_return_line_header_scope");
        builder.HasIndex(x => new { x.SaleItemId, x.SaleId, x.CompanyId, x.ProductCatalogItemId, x.SourceItemType })
            .HasFilter("sale_item_id IS NOT NULL").HasDatabaseName("ix_stock_return_line_sale_source");
        builder.HasIndex(x => new { x.ServiceOrderItemId, x.ServiceOrderId, x.CompanyId, x.ProductCatalogItemId, x.SourceItemType })
            .HasFilter("service_order_item_id IS NOT NULL").HasDatabaseName("ix_stock_return_line_order_source");
        builder.HasIndex(x => new { x.InspectedByEmployeeId, x.CompanyId })
            .HasFilter("inspected_by_employee_id IS NOT NULL").HasDatabaseName("ix_stock_return_line_inspector_company");

        builder.HasOne<StockReturnRecord>().WithMany()
            .HasForeignKey(x => new { x.StockReturnId, x.ShopId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.ShopId, x.CompanyId })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SaleItemRecord>().WithMany()
            .HasForeignKey(x => new { x.SaleItemId, x.SaleId, x.CompanyId, x.ProductCatalogItemId, x.SourceItemType })
            .HasPrincipalKey(x => new { x.Id, x.SaleId, x.CompanyId, x.CatalogItemId, x.ItemKindSnapshot })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ServiceOrderItemRecord>().WithMany()
            .HasForeignKey(x => new { x.ServiceOrderItemId, x.ServiceOrderId, x.CompanyId, x.ProductCatalogItemId, x.SourceItemType })
            .HasPrincipalKey(x => new { x.Id, x.ServiceOrderId, x.CompanyId, x.CatalogItemId, x.ItemType })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<EmployeeRecord>().WithMany()
            .HasForeignKey(x => new { x.InspectedByEmployeeId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
