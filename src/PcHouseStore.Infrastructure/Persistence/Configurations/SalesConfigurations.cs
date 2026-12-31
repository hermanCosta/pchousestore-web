using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Configurations;

public sealed class SaleRecordConfiguration : IEntityTypeConfiguration<SaleRecord>
{
    public void Configure(EntityTypeBuilder<SaleRecord> builder)
    {
        builder.ToTable("sale", table =>
        {
            table.HasCheckConstraint("ck_sale_status", "status IN ('OPEN', 'DELIVERED', 'CANCELLED')");
            table.HasCheckConstraint("ck_sale_currency", "currency_code = 'EUR'");
            table.HasCheckConstraint("ck_sale_total", "total >= 0");
            table.HasCheckConstraint(
                "ck_sale_delivery_state",
                "(status = 'DELIVERED' AND delivered_at IS NOT NULL AND delivered_by_employee_id IS NOT NULL) OR " +
                "(status <> 'DELIVERED' AND delivered_at IS NULL AND delivered_by_employee_id IS NULL)");
            table.HasCheckConstraint(
                "ck_sale_cancellation_state",
                "(status = 'CANCELLED' AND cancelled_at IS NOT NULL AND cancelled_by_employee_id IS NOT NULL) OR " +
                "(status <> 'CANCELLED' AND cancelled_at IS NULL AND cancelled_by_employee_id IS NULL)");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.Id, x.CompanyId })
            .HasName("ak_sale_id_company");
        builder.HasAlternateKey(x => new { x.Id, x.ShopId, x.CompanyId })
            .HasName("ak_sale_id_shop_company");

        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.ShopId).HasColumnName("shop_id").IsRequired();
        builder.Property(x => x.CustomerId).HasColumnName("customer_id").IsRequired();
        builder.Property(x => x.CreatedByEmployeeId).HasColumnName("created_by_employee_id").IsRequired();
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(16).HasDefaultValue("OPEN").IsRequired();
        builder.Property(x => x.CurrencyCode).HasColumnName("currency_code").HasColumnType("character(3)").HasDefaultValue("EUR").IsRequired();
        builder.Property(x => x.Total).HasColumnName("total").HasColumnType("numeric(19,2)").IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.DeliveredAt).HasColumnName("delivered_at").HasColumnType("timestamp with time zone");
        builder.Property(x => x.DeliveredByEmployeeId).HasColumnName("delivered_by_employee_id");
        builder.Property(x => x.CancelledAt).HasColumnName("cancelled_at").HasColumnType("timestamp with time zone");
        builder.Property(x => x.CancelledByEmployeeId).HasColumnName("cancelled_by_employee_id");

        builder.HasIndex(x => x.CompanyId).HasDatabaseName("ix_sale_company_id");
        builder.HasIndex(x => new { x.ShopId, x.CompanyId }).HasDatabaseName("ix_sale_shop_company");
        builder.HasIndex(x => new { x.CustomerId, x.CompanyId }).HasDatabaseName("ix_sale_customer_company");
        builder.HasIndex(x => new { x.CreatedByEmployeeId, x.CompanyId }).HasDatabaseName("ix_sale_created_by_employee_company");
        builder.HasIndex(x => new { x.DeliveredByEmployeeId, x.CompanyId }).HasDatabaseName("ix_sale_delivered_by_employee_company");
        builder.HasIndex(x => new { x.CancelledByEmployeeId, x.CompanyId }).HasDatabaseName("ix_sale_cancelled_by_employee_company");

        builder.HasIndex(x => new { x.ShopId, x.Status, x.CreatedAt, x.Id })
            .IsDescending(false, false, true, true)
            .HasDatabaseName("ix_sale_shop_status_created");

        builder.HasOne<CompanyRecord>().WithMany()
            .HasForeignKey(x => x.CompanyId)
            .HasConstraintName("fk_sale_company")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ShopRecord>().WithMany()
            .HasForeignKey(x => new { x.ShopId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_sale_shop_company")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CustomerRecord>().WithMany()
            .HasForeignKey(x => new { x.CustomerId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_sale_customer_company")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<EmployeeRecord>().WithMany()
            .HasForeignKey(x => new { x.CreatedByEmployeeId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_sale_created_by_employee")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<EmployeeRecord>().WithMany()
            .HasForeignKey(x => new { x.DeliveredByEmployeeId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_sale_delivered_by_employee")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<EmployeeRecord>().WithMany()
            .HasForeignKey(x => new { x.CancelledByEmployeeId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_sale_cancelled_by_employee")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class SaleItemRecordConfiguration : IEntityTypeConfiguration<SaleItemRecord>
{
    public void Configure(EntityTypeBuilder<SaleItemRecord> builder)
    {
        builder.ToTable("sale_item", table =>
        {
            table.HasCheckConstraint("ck_sale_item_kind", "item_kind_snapshot IN ('PRODUCT', 'SERVICE')");
            table.HasCheckConstraint("ck_sale_item_quantity", "quantity > 0");
            table.HasCheckConstraint("ck_sale_item_unit_price", "unit_price >= 0");
            table.HasCheckConstraint("ck_sale_item_line_total", "line_total >= 0 AND line_total = quantity * unit_price");
            table.HasCheckConstraint("ck_sale_item_description", "length(btrim(description_snapshot)) > 0");
            table.HasCheckConstraint(
                "ck_sale_item_refurbished_unit_kind_quantity",
                "refurbished_unit_id IS NULL OR (item_kind_snapshot = 'PRODUCT' AND quantity = 1)");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.Id, x.SaleId, x.CompanyId })
            .HasName("ak_sale_item_id_sale_company");
        builder.HasAlternateKey(x => new { x.Id, x.SaleId, x.CompanyId, x.CatalogItemId, x.ItemKindSnapshot })
            .HasName("ak_sale_item_stock_source");
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.SaleId).HasColumnName("sale_id").IsRequired();
        builder.Property(x => x.CatalogItemId).HasColumnName("catalog_item_id").IsRequired();
        builder.Property(x => x.RefurbishedUnitId).HasColumnName("refurbished_unit_id");
        builder.Property(x => x.ItemKindSnapshot).HasColumnName("item_kind_snapshot").HasMaxLength(16).IsRequired();
        builder.Property(x => x.DescriptionSnapshot).HasColumnName("description_snapshot").HasMaxLength(300).IsRequired();
        builder.Property(x => x.Quantity).HasColumnName("quantity").HasColumnType("integer").IsRequired();
        builder.Property(x => x.UnitPrice).HasColumnName("unit_price").HasColumnType("numeric(19,2)").IsRequired();
        builder.Property(x => x.LineTotal).HasColumnName("line_total").HasColumnType("numeric(19,2)").IsRequired();

        builder.HasIndex(x => new { x.SaleId, x.CompanyId }).HasDatabaseName("ix_sale_item_sale_company");
        builder.HasIndex(x => new { x.CatalogItemId, x.CompanyId }).HasDatabaseName("ix_sale_item_catalog_company");

        builder.HasOne<SaleRecord>().WithMany()
            .HasForeignKey(x => new { x.SaleId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_sale_item_sale_company")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CatalogItemRecord>().WithMany()
            .HasForeignKey(x => new { x.CatalogItemId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_sale_item_catalog_company")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<RefurbishedUnitRecord>().WithMany()
            .HasForeignKey(x => new { x.RefurbishedUnitId, x.CompanyId, x.CatalogItemId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId, x.ProductCatalogItemId })
            .HasConstraintName("fk_sale_item_refurbished_unit_company_product")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class SaleEventRecordConfiguration : IEntityTypeConfiguration<SaleEventRecord>
{
    public void Configure(EntityTypeBuilder<SaleEventRecord> builder)
    {
        builder.ToTable("sale_event", table =>
        {
            table.HasCheckConstraint("ck_sale_event_type", "length(btrim(event_type)) > 0");
            table.HasCheckConstraint("ck_sale_event_payload", "jsonb_typeof(payload_json) IS NOT NULL");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.Id, x.SaleId, x.ShopId, x.CompanyId })
            .HasName("ak_sale_event_scope");

        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.ShopId).HasColumnName("shop_id").IsRequired();
        builder.Property(x => x.SaleId).HasColumnName("sale_id").IsRequired();
        builder.Property(x => x.EmployeeId).HasColumnName("employee_id").IsRequired();
        builder.Property(x => x.EventType).HasColumnName("event_type").HasMaxLength(40).IsRequired();
        builder.Property(x => x.OccurredAt).HasColumnName("occurred_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.PayloadJson).HasColumnName("payload_json").HasColumnType("jsonb").IsRequired();

        builder.HasIndex(x => new { x.ShopId, x.CompanyId }).HasDatabaseName("ix_sale_event_shop_company");
        builder.HasIndex(x => new { x.SaleId, x.ShopId, x.CompanyId, x.OccurredAt, x.Id })
            .HasDatabaseName("ix_sale_event_sale_time");
        builder.HasIndex(x => new { x.EmployeeId, x.CompanyId, x.OccurredAt })
            .HasDatabaseName("ix_sale_event_employee_time");

        builder.HasOne<SaleRecord>().WithMany()
            .HasForeignKey(x => new { x.SaleId, x.ShopId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.ShopId, x.CompanyId })
            .HasConstraintName("fk_sale_event_sale_scope")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ShopRecord>().WithMany()
            .HasForeignKey(x => new { x.ShopId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_sale_event_shop_company")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<EmployeeRecord>().WithMany()
            .HasForeignKey(x => new { x.EmployeeId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_sale_event_employee_company")
            .OnDelete(DeleteBehavior.Restrict);
    }
}
