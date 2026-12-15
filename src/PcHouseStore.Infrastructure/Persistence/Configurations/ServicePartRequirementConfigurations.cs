using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Configurations;

public sealed class ServicePartRequirementRecordConfiguration : IEntityTypeConfiguration<ServicePartRequirementRecord>
{
    public void Configure(EntityTypeBuilder<ServicePartRequirementRecord> builder)
    {
        builder.ToTable("service_part_requirement", table =>
        {
            table.HasCheckConstraint("ck_service_part_requirement_product_source", "source_item_type = 'PRODUCT'");
            table.HasCheckConstraint("ck_service_part_requirement_quantity", "required_quantity > 0");
            table.HasCheckConstraint("ck_service_part_requirement_status", "status IN ('OPEN', 'PARTIALLY_RESERVED', 'RESERVED', 'CANCELLED')");
            table.HasCheckConstraint("ck_service_part_requirement_cancelled", "(status = 'CANCELLED' AND cancelled_at IS NOT NULL) OR (status <> 'CANCELLED' AND cancelled_at IS NULL)");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.Id, x.ServiceOrderId, x.ShopId, x.CompanyId }).HasName("ak_service_part_requirement_order_shop_scope");
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.ShopId).HasColumnName("shop_id").IsRequired();
        builder.Property(x => x.ServiceOrderId).HasColumnName("service_order_id").IsRequired();
        builder.Property(x => x.ServiceOrderItemId).HasColumnName("service_order_item_id").IsRequired();
        builder.Property(x => x.ProductCatalogItemId).HasColumnName("product_catalog_item_id").IsRequired();
        builder.Property(x => x.SourceItemType).HasColumnName("source_item_type").HasMaxLength(20).HasDefaultValue("PRODUCT").IsRequired();
        builder.Property(x => x.RequiredQuantity).HasColumnName("required_quantity").HasColumnType("integer").IsRequired();
        builder.Property(x => x.BlocksWork).HasColumnName("blocks_work").HasDefaultValue(true).IsRequired();
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(24).HasDefaultValue("OPEN").IsRequired();
        builder.Property(x => x.CreatedByEmployeeId).HasColumnName("created_by_employee_id").IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.CancelledAt).HasColumnName("cancelled_at").HasColumnType("timestamp with time zone");
        builder.HasIndex(x => x.ServiceOrderItemId).IsUnique().HasDatabaseName("uq_service_part_requirement_order_item");
        builder.HasIndex(x => new { x.CreatedByEmployeeId, x.CompanyId }).HasDatabaseName("ix_service_part_requirement_employee_company");
        builder.HasIndex(x => new { x.ServiceOrderItemId, x.ServiceOrderId, x.CompanyId, x.ProductCatalogItemId, x.SourceItemType }).HasDatabaseName("ix_service_part_requirement_source_item");
        builder.HasIndex(x => new { x.ShopId, x.CompanyId, x.Status, x.CreatedAt, x.Id }).IsDescending(false, false, false, true, true).HasDatabaseName("ix_service_part_requirement_shop_status_time");
        builder.HasIndex(x => new { x.ProductCatalogItemId, x.ShopId, x.CompanyId, x.Status }).HasDatabaseName("ix_service_part_requirement_product_shop_status");
        builder.HasIndex(x => new { x.ServiceOrderId, x.CompanyId, x.ShopId }).HasDatabaseName("ix_service_part_requirement_order_scope");
        builder.HasOne<ServiceOrderRecord>().WithMany().HasForeignKey(x => new { x.ServiceOrderId, x.CompanyId }).HasPrincipalKey(x => new { x.Id, x.CompanyId }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ShopRecord>().WithMany().HasForeignKey(x => new { x.ShopId, x.CompanyId }).HasPrincipalKey(x => new { x.Id, x.CompanyId }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<EmployeeRecord>().WithMany().HasForeignKey(x => new { x.CreatedByEmployeeId, x.CompanyId }).HasPrincipalKey(x => new { x.Id, x.CompanyId }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ServiceOrderItemRecord>().WithMany().HasForeignKey(x => new { x.ServiceOrderItemId, x.ServiceOrderId, x.CompanyId, x.ProductCatalogItemId, x.SourceItemType }).HasPrincipalKey(x => new { x.Id, x.ServiceOrderId, x.CompanyId, x.CatalogItemId, x.ItemType }).OnDelete(DeleteBehavior.Restrict);
    }
}
