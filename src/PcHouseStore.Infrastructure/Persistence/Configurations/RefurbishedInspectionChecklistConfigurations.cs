using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Configurations;

public sealed class RefurbishedInspectionChecklistRecordConfiguration : IEntityTypeConfiguration<RefurbishedInspectionChecklistRecord>
{
    public void Configure(EntityTypeBuilder<RefurbishedInspectionChecklistRecord> builder)
    {
        builder.ToTable("refurbished_inspection_checklist", table =>
        {
            table.HasCheckConstraint("ck_refurbished_inspection_checklist_version",
                "length(btrim(version)) BETWEEN 1 AND 80");
            table.HasCheckConstraint("ck_refurbished_inspection_checklist_items_json",
                "jsonb_typeof(items_json) = 'array' AND jsonb_array_length(items_json) > 0");
            table.HasCheckConstraint("ck_refurbished_inspection_checklist_item_shape",
                "NOT jsonb_path_exists(items_json, '$[*] ? (@.item_id == null || @.name == null || @.required == null)')");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.Id, x.CompanyId }).HasName("ak_refurbished_inspection_checklist_id_company");
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.ProductCategoryId).HasColumnName("product_category_id").IsRequired();
        builder.Property(x => x.Version).HasColumnName("version").HasMaxLength(80).IsRequired();
        builder.Property(x => x.ItemsJson).HasColumnName("items_json").HasColumnType("jsonb").IsRequired();
        builder.Property(x => x.IsActive).HasColumnName("is_active").HasDefaultValue(true).IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamp with time zone").IsRequired();

        builder.HasIndex(x => new { x.CompanyId, x.ProductCategoryId, x.Version }).IsUnique()
            .HasDatabaseName("uq_refurbished_inspection_checklist_category_version");
        builder.HasIndex(x => new { x.CompanyId, x.ProductCategoryId }).IsUnique()
            .HasFilter("is_active = TRUE")
            .HasDatabaseName("uq_refurbished_inspection_checklist_one_active_per_category");

        builder.HasOne<CompanyRecord>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProductCategoryRecord>().WithMany()
            .HasForeignKey(x => new { x.ProductCategoryId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_refurbished_inspection_checklist_category_company")
            .OnDelete(DeleteBehavior.Restrict);
    }
}
