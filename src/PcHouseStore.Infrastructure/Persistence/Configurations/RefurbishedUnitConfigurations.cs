using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Configurations;

public sealed class RefurbishedConditionGradeRecordConfiguration : IEntityTypeConfiguration<RefurbishedConditionGradeRecord>
{
    public void Configure(EntityTypeBuilder<RefurbishedConditionGradeRecord> builder)
    {
        builder.ToTable("refurbished_condition_grade", table =>
        {
            table.HasCheckConstraint("ck_refurbished_condition_grade_code", "code IN ('A', 'B', 'C')");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.Id, x.CompanyId }).HasName("ak_refurbished_condition_grade_id_company");
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.Code).HasColumnName("code").HasMaxLength(1).IsRequired();
        builder.Property(x => x.Name).HasColumnName("name").HasMaxLength(80).IsRequired();
        builder.Property(x => x.IsActive).HasColumnName("is_active").HasDefaultValue(true).IsRequired();
        builder.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique().HasDatabaseName("uq_refurbished_condition_grade_company_code");
        builder.HasOne<CompanyRecord>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class RefurbishedUnitAssetCodeCounterRecordConfiguration : IEntityTypeConfiguration<RefurbishedUnitAssetCodeCounterRecord>
{
    public void Configure(EntityTypeBuilder<RefurbishedUnitAssetCodeCounterRecord> builder)
    {
        builder.ToTable("refurbished_unit_asset_code_counter", table =>
            table.HasCheckConstraint("ck_refurbished_unit_asset_code_counter_next_number", "next_number > 0"));
        builder.HasKey(x => x.CompanyId);
        builder.Property(x => x.CompanyId).HasColumnName("company_id").ValueGeneratedNever();
        builder.Property(x => x.NextNumber).HasColumnName("next_number").HasDefaultValue(1L).IsRequired();
        builder.HasOne<CompanyRecord>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class RefurbishedUnitRecordConfiguration : IEntityTypeConfiguration<RefurbishedUnitRecord>
{
    public void Configure(EntityTypeBuilder<RefurbishedUnitRecord> builder)
    {
        builder.ToTable("refurbished_unit", table =>
        {
            table.HasCheckConstraint("ck_refurbished_unit_serialized_product", "is_serialized_unit_product = TRUE");
            table.HasCheckConstraint("ck_refurbished_unit_status", "status IN ('AVAILABLE', 'RESERVED', 'IN_TRANSIT', 'SOLD', 'QUARANTINED', 'DISPOSED')");
            table.HasCheckConstraint("ck_refurbished_unit_functional_test_status", "functional_test_status IN ('NOT_TESTED', 'IN_PROGRESS', 'PASSED', 'FAILED')");
            table.HasCheckConstraint("ck_refurbished_unit_acquisition_cost", "acquisition_cost >= 0");
            table.HasCheckConstraint("ck_refurbished_unit_sale_price", "sale_price >= 0");
            table.HasCheckConstraint("ck_refurbished_unit_current_shop_status",
                "((status IN ('AVAILABLE', 'RESERVED', 'QUARANTINED')) AND current_shop_id IS NOT NULL) OR ((status IN ('IN_TRANSIT', 'SOLD', 'DISPOSED')) AND current_shop_id IS NULL)");
            table.HasCheckConstraint("ck_refurbished_unit_asset_code", "asset_code ~ '^refurb-[0-9]{6,}$'");
            table.HasCheckConstraint("ck_refurbished_unit_serial_identity",
                "(manufacturer_name_normalized IS NULL OR length(btrim(manufacturer_name_normalized)) > 0) AND (serial_number_normalized IS NULL OR length(btrim(serial_number_normalized)) > 0)");
            table.HasCheckConstraint("ck_refurbished_unit_brand_model",
                "length(btrim(brand)) > 0 AND length(btrim(model)) > 0");
            table.HasCheckConstraint("ck_refurbished_unit_version", "version > 0");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.Id, x.CompanyId }).HasName("ak_refurbished_unit_id_company");
        builder.HasAlternateKey(x => new { x.Id, x.CompanyId, x.ProductCatalogItemId })
            .HasName("ak_refurbished_unit_id_company_product");
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.ProductCatalogItemId).HasColumnName("product_catalog_item_id").IsRequired();
        builder.Property(x => x.IsSerializedUnitProduct).HasColumnName("is_serialized_unit_product")
            .HasDefaultValue(true).ValueGeneratedOnAdd().IsRequired();
        builder.Property(x => x.CurrentShopId).HasColumnName("current_shop_id");
        builder.Property(x => x.AssetCode).HasColumnName("asset_code").HasMaxLength(32).ValueGeneratedOnAdd().IsRequired();
        builder.Property(x => x.ManufacturerNameNormalized).HasColumnName("manufacturer_name_normalized").HasMaxLength(160);
        builder.Property(x => x.SerialNumberNormalized).HasColumnName("serial_number_normalized").HasMaxLength(160);
        builder.Property(x => x.Brand).HasColumnName("brand").HasMaxLength(160).IsRequired();
        builder.Property(x => x.Model).HasColumnName("model").HasMaxLength(160).IsRequired();
        builder.Property(x => x.AcquisitionSource).HasColumnName("acquisition_source").HasMaxLength(200);
        builder.Property(x => x.AcquisitionReference).HasColumnName("acquisition_reference").HasColumnType("text");
        builder.Property(x => x.AcquisitionNotes).HasColumnName("acquisition_notes").HasColumnType("text");
        builder.Property(x => x.ConditionGradeId).HasColumnName("condition_grade_id").IsRequired();
        builder.Property(x => x.FunctionalTestStatus).HasColumnName("functional_test_status").HasMaxLength(24).HasDefaultValue("NOT_TESTED").IsRequired();
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(24).HasDefaultValue("AVAILABLE").IsRequired();
        builder.Property(x => x.Description).HasColumnName("description").HasColumnType("text");
        builder.Property(x => x.KnownCosmeticDefects).HasColumnName("known_cosmetic_defects").HasColumnType("text");
        builder.Property(x => x.AcquisitionDate).HasColumnName("acquisition_date").HasColumnType("date").IsRequired();
        builder.Property(x => x.AcquisitionCost).HasColumnName("acquisition_cost").HasPrecision(19, 2).IsRequired();
        builder.Property(x => x.SalePrice).HasColumnName("sale_price").HasPrecision(19, 2).IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.Version).HasColumnName("version").HasDefaultValue(1L).IsRequired();

        builder.HasIndex(x => new { x.CompanyId, x.AssetCode }).IsUnique().HasDatabaseName("uq_refurbished_unit_company_asset_code");
        builder.HasIndex(x => new { x.CompanyId, x.ManufacturerNameNormalized, x.SerialNumberNormalized })
            .IsUnique()
            .HasFilter("manufacturer_name_normalized IS NOT NULL AND manufacturer_name_normalized <> '' AND serial_number_normalized IS NOT NULL AND serial_number_normalized <> ''")
            .HasDatabaseName("uq_refurbished_unit_company_manufacturer_serial");
        builder.HasIndex(x => new { x.CompanyId, x.CurrentShopId, x.Status }).HasDatabaseName("ix_refurbished_unit_company_shop_status");
        builder.HasIndex(x => new { x.CompanyId, x.Status, x.Id }).HasDatabaseName("ix_refurbished_unit_company_status_id");

        builder.HasOne<CompanyRecord>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CatalogItemRecord>().WithMany()
            .HasForeignKey(x => new { x.ProductCatalogItemId, x.CompanyId, x.IsSerializedUnitProduct })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId, x.IsSerializedUnitProduct })
            .HasConstraintName("fk_refurbished_unit_serialized_catalog_item")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ShopRecord>().WithMany()
            .HasForeignKey(x => new { x.CurrentShopId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_refurbished_unit_current_shop_company")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<RefurbishedConditionGradeRecord>().WithMany()
            .HasForeignKey(x => new { x.ConditionGradeId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_refurbished_unit_condition_grade_company")
            .OnDelete(DeleteBehavior.Restrict);
    }
}
