using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Configurations;

public sealed class ManualPartsToBuyEntryRecordConfiguration : IEntityTypeConfiguration<ManualPartsToBuyEntryRecord>
{
    public void Configure(EntityTypeBuilder<ManualPartsToBuyEntryRecord> builder)
    {
        builder.ToTable("manual_part_to_buy", table =>
        {
            table.HasCheckConstraint("ck_manual_part_to_buy_quantity", "quantity > 0");
            table.HasCheckConstraint(
                "ck_manual_part_to_buy_source",
                "(product_catalog_item_id IS NOT NULL AND description IS NULL) OR (product_catalog_item_id IS NULL AND description IS NOT NULL AND length(btrim(description)) > 0)");
        });
        builder.HasKey(x => x.Id).HasName("pk_manual_part_to_buy");
        builder.HasAlternateKey(x => new { x.Id, x.ShopId, x.CompanyId })
            .HasName("ak_manual_part_to_buy_shop_scope");
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.ShopId).HasColumnName("shop_id").IsRequired();
        builder.Property(x => x.ProductCatalogItemId).HasColumnName("product_catalog_item_id");
        builder.Property(x => x.Description).HasColumnName("description").HasColumnType("text");
        builder.Property(x => x.Quantity).HasColumnName("quantity").HasDefaultValue(1).IsRequired();
        builder.Property(x => x.CreatedByEmployeeId).HasColumnName("created_by_employee_id").IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.UpdatedByEmployeeId).HasColumnName("updated_by_employee_id").IsRequired();
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamp with time zone").IsRequired();

        builder.HasIndex(x => new { x.ShopId, x.CompanyId, x.CreatedAt, x.Id })
            .IsDescending(false, false, true, true)
            .HasDatabaseName("ix_manual_part_to_buy_shop_created");
        builder.HasIndex(x => new { x.ProductCatalogItemId, x.CompanyId })
            .HasDatabaseName("ix_manual_part_to_buy_product_company");
        builder.HasIndex(x => new { x.CreatedByEmployeeId, x.CompanyId })
            .HasDatabaseName("ix_manual_part_to_buy_created_by_company");
        builder.HasIndex(x => new { x.UpdatedByEmployeeId, x.CompanyId })
            .HasDatabaseName("ix_manual_part_to_buy_updated_by_company");
        builder.HasIndex(x => x.CompanyId)
            .HasDatabaseName("ix_manual_part_to_buy_company");

        builder.HasOne<CompanyRecord>().WithMany().HasForeignKey(x => x.CompanyId)
            .HasConstraintName("fk_manual_part_to_buy_company")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ShopRecord>().WithMany().HasForeignKey(x => new { x.ShopId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_manual_part_to_buy_shop")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CatalogItemRecord>().WithMany().HasForeignKey(x => new { x.ProductCatalogItemId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_manual_part_to_buy_product_company")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<EmployeeRecord>().WithMany().HasForeignKey(x => new { x.CreatedByEmployeeId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_manual_part_to_buy_created_by")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<EmployeeRecord>().WithMany().HasForeignKey(x => new { x.UpdatedByEmployeeId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_manual_part_to_buy_updated_by")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(x => x.References).WithOne()
            .HasForeignKey(x => new { x.ManualPartToBuyId, x.ShopId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.ShopId, x.CompanyId })
            .HasConstraintName("fk_manual_part_to_buy_reference_entry")
            .OnDelete(DeleteBehavior.Cascade);
    }
}
