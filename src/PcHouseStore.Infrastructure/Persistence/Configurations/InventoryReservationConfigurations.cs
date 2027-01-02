using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Configurations;

public sealed class InventoryReservationRecordConfiguration : IEntityTypeConfiguration<InventoryReservationRecord>
{
    public void Configure(EntityTypeBuilder<InventoryReservationRecord> builder)
    {
        builder.ToTable("inventory_reservation", table =>
        {
            table.HasCheckConstraint("ck_inventory_reservation_status",
                "status IN ('ACTIVE', 'PARTIALLY_CONSUMED', 'CONSUMED', 'RELEASED')");
            table.HasCheckConstraint("ck_inventory_reservation_owner",
                "(service_order_id IS NOT NULL AND sale_id IS NULL) OR (service_order_id IS NULL AND sale_id IS NOT NULL)");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.Id, x.ShopId, x.CompanyId })
            .HasName("ak_inventory_reservation_scope");

        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.ShopId).HasColumnName("shop_id").IsRequired();
        builder.Property(x => x.ServiceOrderId).HasColumnName("service_order_id");
        builder.Property(x => x.SaleId).HasColumnName("sale_id");
        builder.Property(x => x.CreatedByEmployeeId).HasColumnName("created_by_employee_id").IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(24).HasDefaultValue("ACTIVE").IsRequired();

        builder.HasIndex(x => new { x.ServiceOrderId, x.CompanyId, x.ShopId, x.CreatedAt, x.Id })
            .IsDescending(false, false, false, true, true)
            .HasDatabaseName("ix_inventory_reservation_order_time");
        builder.HasIndex(x => new { x.SaleId, x.ShopId, x.CompanyId })
            .HasDatabaseName("ix_inventory_reservation_sale_scope");
        builder.HasIndex(x => new { x.SaleId, x.CompanyId, x.ShopId, x.CreatedAt, x.Id })
            .IsDescending(false, false, false, true, true)
            .HasDatabaseName("ix_inventory_reservation_sale_time");
        builder.HasIndex(x => new { x.ShopId, x.CompanyId, x.Status, x.CreatedAt })
            .IsDescending(false, false, false, true)
            .HasDatabaseName("ix_inventory_reservation_shop_status");
        builder.HasIndex(x => new { x.CreatedByEmployeeId, x.CompanyId })
            .HasDatabaseName("ix_inventory_reservation_employee_company");

        builder.HasOne<ServiceOrderRecord>().WithMany()
            .HasForeignKey(x => new { x.ServiceOrderId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SaleRecord>().WithMany()
            .HasForeignKey(x => new { x.SaleId, x.ShopId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.ShopId, x.CompanyId })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ShopRecord>().WithMany()
            .HasForeignKey(x => new { x.ShopId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<EmployeeRecord>().WithMany()
            .HasForeignKey(x => new { x.CreatedByEmployeeId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class InventoryReservationLineRecordConfiguration : IEntityTypeConfiguration<InventoryReservationLineRecord>
{
    public void Configure(EntityTypeBuilder<InventoryReservationLineRecord> builder)
    {
        builder.ToTable("inventory_reservation_line", table =>
        {
            table.HasCheckConstraint("ck_inventory_reservation_line_product_source", "source_item_type = 'PRODUCT'");
            table.HasCheckConstraint(
                "ck_inventory_reservation_line_stock_target",
                "(shop_inventory_id IS NOT NULL AND refurbished_unit_id IS NULL) OR " +
                "(shop_inventory_id IS NULL AND refurbished_unit_id IS NOT NULL)");
            table.HasCheckConstraint("ck_inventory_reservation_line_source",
                "(service_order_item_id IS NOT NULL AND sale_item_id IS NULL AND service_order_id IS NOT NULL AND sale_id IS NULL) OR " +
                "(service_order_item_id IS NULL AND sale_item_id IS NOT NULL AND service_order_id IS NULL AND sale_id IS NOT NULL)");
            table.HasCheckConstraint("ck_inventory_reservation_line_quantities",
                "quantity_requested > 0 AND quantity_reserved > 0 AND quantity_reserved <= quantity_requested " +
                "AND quantity_consumed >= 0 AND quantity_reversed >= 0 AND quantity_released >= 0 " +
                "AND quantity_reversed <= quantity_consumed " +
                "AND (quantity_consumed::bigint - quantity_reversed::bigint) + quantity_released::bigint <= quantity_reserved::bigint");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.Id, x.ShopId, x.CompanyId, x.ProductCatalogItemId })
            .HasName("ak_inventory_reservation_line_movement_scope");

        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.ShopId).HasColumnName("shop_id").IsRequired();
        builder.Property(x => x.ServiceOrderId).HasColumnName("service_order_id");
        builder.Property(x => x.SaleId).HasColumnName("sale_id");
        builder.Property(x => x.ReservationId).HasColumnName("reservation_id").IsRequired();
        builder.Property(x => x.ServiceOrderItemId).HasColumnName("service_order_item_id");
        builder.Property(x => x.SaleItemId).HasColumnName("sale_item_id");
        builder.Property(x => x.ProductCatalogItemId).HasColumnName("product_catalog_item_id").IsRequired();
        builder.Property(x => x.ShopInventoryId).HasColumnName("shop_inventory_id");
        builder.Property(x => x.RefurbishedUnitId).HasColumnName("refurbished_unit_id");
        builder.Property(x => x.SourceItemType).HasColumnName("source_item_type").HasMaxLength(20).HasDefaultValue("PRODUCT").IsRequired();
        builder.Property(x => x.QuantityRequested).HasColumnName("quantity_requested").HasColumnType("integer").IsRequired();
        builder.Property(x => x.QuantityReserved).HasColumnName("quantity_reserved").HasColumnType("integer").IsRequired();
        builder.Property(x => x.QuantityConsumed).HasColumnName("quantity_consumed").HasColumnType("integer").HasDefaultValue(0).IsRequired();
        builder.Property(x => x.QuantityReversed).HasColumnName("quantity_reversed").HasColumnType("integer").HasDefaultValue(0).IsRequired();
        builder.Property(x => x.QuantityReleased).HasColumnName("quantity_released").HasColumnType("integer").HasDefaultValue(0).IsRequired();

        builder.HasIndex(x => new { x.ReservationId, x.ShopId, x.CompanyId })
            .HasDatabaseName("ix_inventory_reservation_line_header_scope");
        builder.HasIndex(x => new { x.ServiceOrderItemId, x.ServiceOrderId, x.CompanyId, x.ProductCatalogItemId, x.SourceItemType })
            .HasDatabaseName("ix_inventory_reservation_line_source_order_item");
        builder.HasIndex(x => new { x.SaleItemId, x.SaleId, x.CompanyId, x.ProductCatalogItemId, x.SourceItemType })
            .HasDatabaseName("ix_inventory_reservation_line_source_sale_item");
        builder.HasIndex(x => new { x.ShopInventoryId, x.ShopId, x.CompanyId, x.ProductCatalogItemId })
            .HasDatabaseName("ix_inventory_reservation_line_inventory_scope");
        builder.HasIndex(x => new { x.RefurbishedUnitId, x.CompanyId })
            .HasFilter("refurbished_unit_id IS NOT NULL")
            .HasDatabaseName("ix_inventory_reservation_line_refurbished_unit");
        builder.HasIndex(x => new { x.RefurbishedUnitId, x.CompanyId })
            .IsUnique()
            .HasFilter("refurbished_unit_id IS NOT NULL AND (quantity_reserved - quantity_consumed + quantity_reversed - quantity_released) > 0")
            .HasDatabaseName("uq_inventory_reservation_line_active_refurbished_unit");

        builder.HasOne<InventoryReservationRecord>().WithMany()
            .HasForeignKey(x => new { x.ReservationId, x.ShopId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.ShopId, x.CompanyId })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ServiceOrderItemRecord>().WithMany()
            .HasForeignKey(x => new { x.ServiceOrderItemId, x.ServiceOrderId, x.CompanyId, x.ProductCatalogItemId, x.SourceItemType })
            .HasPrincipalKey(x => new { x.Id, x.ServiceOrderId, x.CompanyId, x.CatalogItemId, x.ItemType })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SaleItemRecord>().WithMany()
            .HasForeignKey(x => new { x.SaleItemId, x.SaleId, x.CompanyId, x.ProductCatalogItemId, x.SourceItemType })
            .HasPrincipalKey(x => new { x.Id, x.SaleId, x.CompanyId, x.CatalogItemId, x.ItemKindSnapshot })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ShopInventoryRecord>().WithMany()
            .HasForeignKey(x => new { x.ShopInventoryId, x.ShopId, x.CompanyId, x.ProductCatalogItemId })
            .HasPrincipalKey(x => new { x.Id, x.ShopId, x.CompanyId, x.ProductCatalogItemId })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<RefurbishedUnitRecord>().WithMany()
            .HasForeignKey(x => new { x.RefurbishedUnitId, x.CompanyId, x.ProductCatalogItemId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId, x.ProductCatalogItemId })
            .HasConstraintName("fk_inventory_reservation_line_refurbished_unit")
            .OnDelete(DeleteBehavior.Restrict);
    }
}
