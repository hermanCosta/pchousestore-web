using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Configurations;

public sealed class ShopInventoryRecordConfiguration : IEntityTypeConfiguration<ShopInventoryRecord>
{
    public void Configure(EntityTypeBuilder<ShopInventoryRecord> builder)
    {
        builder.ToTable("shop_inventory", table =>
        {
            table.HasCheckConstraint("ck_shop_inventory_quantity_product", "is_quantity_tracked_product = TRUE");
            table.HasCheckConstraint("ck_shop_inventory_quantity_reserved", "quantity_reserved >= 0");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.Id, x.ShopId, x.CompanyId, x.ProductCatalogItemId })
            .HasName("ak_shop_inventory_scope_product");
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.ShopId).HasColumnName("shop_id").IsRequired();
        builder.Property(x => x.ProductCatalogItemId).HasColumnName("product_catalog_item_id").IsRequired();
        builder.Property(x => x.IsQuantityTrackedProduct).HasColumnName("is_quantity_tracked_product").HasDefaultValue(true).IsRequired();
        builder.Property(x => x.QuantityOnHand).HasColumnName("quantity_on_hand").HasColumnType("integer").HasDefaultValue(0).IsRequired();
        builder.Property(x => x.QuantityReserved).HasColumnName("quantity_reserved").HasColumnType("integer").HasDefaultValue(0).IsRequired();

        builder.HasIndex(x => new { x.ShopId, x.ProductCatalogItemId }).IsUnique().HasDatabaseName("uq_shop_inventory_shop_product");
        builder.HasIndex(x => new { x.ShopId, x.CompanyId }).HasDatabaseName("ix_shop_inventory_shop_company");
        builder.HasIndex(x => new { x.ProductCatalogItemId, x.CompanyId, x.IsQuantityTrackedProduct }).HasDatabaseName("ix_shop_inventory_catalog_item_eligibility");

        builder.HasOne<ShopRecord>().WithMany()
            .HasForeignKey(x => new { x.ShopId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CatalogItemRecord>().WithMany()
            .HasForeignKey(x => new { x.ProductCatalogItemId, x.CompanyId, x.IsQuantityTrackedProduct })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId, x.IsQuantityTrackedProduct })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class InventoryMovementRecordConfiguration : IEntityTypeConfiguration<InventoryMovementRecord>
{
    public void Configure(EntityTypeBuilder<InventoryMovementRecord> builder)
    {
        builder.ToTable("inventory_movement", table =>
        {
            table.HasCheckConstraint("ck_inventory_movement_quantity_delta", "quantity_delta <> 0");
            table.HasCheckConstraint("ck_inventory_movement_kind_delta",
                "(movement_kind IN ('RECEIPT', 'ADJUSTMENT_IN', 'SERVICE_CONSUMPTION_REVERSAL', 'RETURN_IN') AND quantity_delta > 0) OR " +
                "(movement_kind IN ('ADJUSTMENT_OUT', 'SERVICE_CONSUMPTION', 'SALE_CONSUMPTION') AND quantity_delta < 0)");
            table.HasCheckConstraint(
                "ck_inventory_movement_reservation_line",
                "(movement_kind IN ('SERVICE_CONSUMPTION', 'SERVICE_CONSUMPTION_REVERSAL') AND inventory_reservation_line_id IS NOT NULL) OR " +
                "(movement_kind = 'SALE_CONSUMPTION') OR (movement_kind NOT IN ('SERVICE_CONSUMPTION', 'SERVICE_CONSUMPTION_REVERSAL', 'SALE_CONSUMPTION') AND inventory_reservation_line_id IS NULL)");
            table.HasCheckConstraint("ck_inventory_movement_sale_source",
                "((movement_kind = 'SALE_CONSUMPTION' AND sale_id IS NOT NULL AND sale_item_id IS NOT NULL) OR " +
                "(movement_kind <> 'SALE_CONSUMPTION' AND sale_id IS NULL AND sale_item_id IS NULL))");
            table.HasCheckConstraint("ck_inventory_movement_stock_return_source", "((movement_kind = 'RETURN_IN' AND stock_return_line_id IS NOT NULL) OR (movement_kind <> 'RETURN_IN' AND stock_return_line_id IS NULL))");
            table.HasCheckConstraint("ck_inventory_movement_reason", "length(btrim(reason)) > 0");
            table.HasCheckConstraint(
                "ck_inventory_movement_reversal_reference",
                "(movement_kind = 'SERVICE_CONSUMPTION_REVERSAL' AND reversal_of_inventory_movement_id IS NOT NULL) OR " +
                "(movement_kind <> 'SERVICE_CONSUMPTION_REVERSAL' AND reversal_of_inventory_movement_id IS NULL)");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.ShopId).HasColumnName("shop_id").IsRequired();
        builder.Property(x => x.ProductCatalogItemId).HasColumnName("product_catalog_item_id").IsRequired();
        builder.Property(x => x.ShopInventoryId).HasColumnName("shop_inventory_id").IsRequired();
        builder.Property(x => x.QuantityDelta).HasColumnName("quantity_delta").HasColumnType("integer").IsRequired();
        builder.Property(x => x.MovementKind).HasColumnName("movement_kind").HasMaxLength(32).IsRequired();
        builder.Property(x => x.EmployeeId).HasColumnName("employee_id").IsRequired();
        builder.Property(x => x.OccurredAt).HasColumnName("occurred_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(500).IsRequired();
        builder.Property(x => x.InventoryReservationLineId).HasColumnName("inventory_reservation_line_id");
        builder.Property(x => x.ReversalOfInventoryMovementId).HasColumnName("reversal_of_inventory_movement_id");
        builder.Property(x => x.SaleId).HasColumnName("sale_id");
        builder.Property(x => x.SaleItemId).HasColumnName("sale_item_id");
        builder.Property(x => x.StockReturnLineId).HasColumnName("stock_return_line_id");

        builder.HasIndex(x => new { x.ShopInventoryId, x.ShopId, x.CompanyId, x.ProductCatalogItemId }).HasDatabaseName("ix_inventory_movement_inventory_scope");
        builder.HasIndex(x => new { x.ShopId, x.ProductCatalogItemId, x.OccurredAt, x.Id })
            .IsDescending(false, false, true, true).HasDatabaseName("ix_inventory_movement_shop_product_time");
        builder.HasIndex(x => new { x.ShopId, x.CompanyId }).HasDatabaseName("ix_inventory_movement_shop_company");
        builder.HasIndex(x => new { x.EmployeeId, x.CompanyId }).HasDatabaseName("ix_inventory_movement_employee_company");
        builder.HasIndex(x => new { x.InventoryReservationLineId, x.ShopInventoryId, x.ShopId, x.CompanyId, x.ProductCatalogItemId })
            .HasFilter("inventory_reservation_line_id IS NOT NULL")
            .HasDatabaseName("ix_inventory_movement_reservation_line_scope");
        builder.HasIndex(x => x.ReversalOfInventoryMovementId)
            .HasFilter("reversal_of_inventory_movement_id IS NOT NULL")
            .HasDatabaseName("ix_inventory_movement_reversal_source");
        builder.HasIndex(x => new { x.SaleId, x.ShopId, x.CompanyId })
            .HasDatabaseName("ix_inventory_movement_sale_scope");
        builder.HasIndex(x => new { x.SaleItemId, x.SaleId, x.CompanyId })
            .HasDatabaseName("ix_inventory_movement_sale_item_scope");

        builder.HasOne<InventoryMovementRecord>().WithMany()
            .HasForeignKey(x => x.ReversalOfInventoryMovementId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SaleRecord>().WithMany()
            .HasForeignKey(x => new { x.SaleId, x.ShopId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.ShopId, x.CompanyId })
            .HasConstraintName("FK_inventory_movement_sale_scope")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SaleItemRecord>().WithMany()
            .HasForeignKey(x => new { x.SaleItemId, x.SaleId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.SaleId, x.CompanyId })
            .HasConstraintName("FK_inventory_movement_sale_item_scope")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ShopInventoryRecord>().WithMany()
            .HasForeignKey(x => new { x.ShopInventoryId, x.ShopId, x.CompanyId, x.ProductCatalogItemId })
            .HasPrincipalKey(x => new { x.Id, x.ShopId, x.CompanyId, x.ProductCatalogItemId })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ShopRecord>().WithMany()
            .HasForeignKey(x => new { x.ShopId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<InventoryReservationLineRecord>().WithMany()
            .HasForeignKey(x => new
            {
                x.InventoryReservationLineId,
                x.ShopInventoryId,
                x.ShopId,
                x.CompanyId,
                x.ProductCatalogItemId
            })
            .HasPrincipalKey(x => new
            {
                x.Id,
                x.ShopInventoryId,
                x.ShopId,
                x.CompanyId,
                x.ProductCatalogItemId
            })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new
        {
            x.StockReturnLineId,
            x.ShopId,
            x.CompanyId,
            x.ProductCatalogItemId
        })
            .IsUnique()
            .HasFilter("stock_return_line_id IS NOT NULL")
            .HasDatabaseName("uq_inventory_movement_stock_return_line");
        builder.HasOne<StockReturnLineRecord>().WithMany()
            .HasForeignKey(x => new { x.StockReturnLineId, x.ShopId, x.CompanyId, x.ProductCatalogItemId })
            .HasPrincipalKey(x => new { x.Id, x.ShopId, x.CompanyId, x.ProductCatalogItemId })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<EmployeeRecord>().WithMany()
            .HasForeignKey(x => new { x.EmployeeId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
