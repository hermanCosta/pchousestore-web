using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Configurations;

public sealed class ProductAttributeDefinitionRecordConfiguration : IEntityTypeConfiguration<ProductAttributeDefinitionRecord>
{
    public void Configure(EntityTypeBuilder<ProductAttributeDefinitionRecord> builder)
    {
        builder.ToTable("product_attribute_definition", table =>
        {
            table.HasCheckConstraint("ck_product_attribute_definition_data_type", "data_type IN ('TEXT', 'NUMBER', 'BOOLEAN', 'DATE', 'OPTION')");
            table.HasCheckConstraint("ck_product_attribute_definition_display_order", "display_order >= 0");
            table.HasCheckConstraint("ck_product_attribute_definition_validation_json", "validation_json IS NULL OR jsonb_typeof(validation_json) = 'object'");
            table.HasCheckConstraint("ck_product_attribute_definition_allowed_options_json", "allowed_options_json IS NULL OR jsonb_typeof(allowed_options_json) = 'array'");
            table.HasCheckConstraint("ck_product_attribute_definition_option_values",
                "(data_type = 'OPTION' AND allowed_options_json IS NOT NULL) OR (data_type <> 'OPTION' AND allowed_options_json IS NULL)");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.Id, x.CompanyId }).HasName("ak_product_attribute_definition_id_company");
        builder.HasAlternateKey(x => new { x.Id, x.CompanyId, x.ProductCategoryId })
            .HasName("ak_product_attribute_definition_category_scope");
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.ProductCategoryId).HasColumnName("product_category_id").IsRequired();
        builder.Property(x => x.Code).HasColumnName("code").HasMaxLength(60).IsRequired();
        builder.Property(x => x.Name).HasColumnName("name").HasMaxLength(120).IsRequired();
        builder.Property(x => x.DataType).HasColumnName("data_type").HasMaxLength(16).IsRequired();
        builder.Property(x => x.UnitOfMeasure).HasColumnName("unit_of_measure").HasMaxLength(32);
        builder.Property(x => x.ValidationJson).HasColumnName("validation_json").HasColumnType("jsonb");
        builder.Property(x => x.AllowedOptionsJson).HasColumnName("allowed_options_json").HasColumnType("jsonb");
        builder.Property(x => x.DisplayOrder).HasColumnName("display_order").HasDefaultValue(0).IsRequired();
        builder.Property(x => x.IsRequired).HasColumnName("is_required").HasDefaultValue(false).IsRequired();
        builder.Property(x => x.IsActive).HasColumnName("is_active").HasDefaultValue(true).IsRequired();

        builder.HasIndex(x => new { x.CompanyId, x.ProductCategoryId, x.Code }).IsUnique()
            .HasDatabaseName("uq_product_attribute_definition_category_code");
        builder.HasIndex(x => new { x.CompanyId, x.ProductCategoryId, x.IsActive, x.DisplayOrder })
            .HasDatabaseName("ix_product_attribute_definition_category_order");

        builder.HasOne<CompanyRecord>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProductCategoryRecord>().WithMany()
            .HasForeignKey(x => new { x.ProductCategoryId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_product_attribute_definition_category_company")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class RefurbishedUnitAttributeValueRecordConfiguration : IEntityTypeConfiguration<RefurbishedUnitAttributeValueRecord>
{
    public void Configure(EntityTypeBuilder<RefurbishedUnitAttributeValueRecord> builder)
    {
        builder.ToTable("refurbished_unit_attribute_value", table =>
        {
            table.HasCheckConstraint("ck_refurbished_unit_attribute_value_exactly_one_type",
                "num_nonnulls(text_value, number_value, boolean_value, date_value, option_value) = 1");
            table.HasCheckConstraint("ck_refurbished_unit_attribute_value_text", "text_value IS NULL OR length(btrim(text_value)) > 0");
            table.HasCheckConstraint("ck_refurbished_unit_attribute_value_option", "option_value IS NULL OR length(btrim(option_value)) > 0");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.Id, x.CompanyId }).HasName("ak_refurbished_unit_attribute_value_id_company");
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.RefurbishedUnitId).HasColumnName("refurbished_unit_id").IsRequired();
        builder.Property(x => x.ProductAttributeDefinitionId).HasColumnName("product_attribute_definition_id").IsRequired();
        builder.Property(x => x.TextValue).HasColumnName("text_value").HasColumnType("text");
        builder.Property(x => x.NumberValue).HasColumnName("number_value").HasPrecision(19, 4);
        builder.Property(x => x.BooleanValue).HasColumnName("boolean_value");
        builder.Property(x => x.DateValue).HasColumnName("date_value").HasColumnType("date");
        builder.Property(x => x.OptionValue).HasColumnName("option_value").HasMaxLength(200);

        builder.HasIndex(x => new { x.RefurbishedUnitId, x.ProductAttributeDefinitionId }).IsUnique()
            .HasDatabaseName("uq_refurbished_unit_attribute_value_unit_definition");
        builder.HasIndex(x => new { x.ProductAttributeDefinitionId, x.CompanyId })
            .HasDatabaseName("ix_refurbished_unit_attribute_value_definition_company");

        builder.HasOne<RefurbishedUnitRecord>().WithMany()
            .HasForeignKey(x => new { x.RefurbishedUnitId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_refurbished_unit_attribute_value_unit_company")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProductAttributeDefinitionRecord>().WithMany()
            .HasForeignKey(x => new { x.ProductAttributeDefinitionId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_refurbished_unit_attribute_value_definition_company")
            .OnDelete(DeleteBehavior.Restrict);
    }
}
