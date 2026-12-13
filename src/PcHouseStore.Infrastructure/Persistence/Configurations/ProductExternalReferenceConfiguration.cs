using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Configurations;

public sealed class ProductExternalReferenceRecordConfiguration : IEntityTypeConfiguration<ProductExternalReferenceRecord>
{
    public void Configure(EntityTypeBuilder<ProductExternalReferenceRecord> builder)
    {
        builder.ToTable("product_external_reference", table =>
        {
            table.HasCheckConstraint("ck_product_external_reference_sort_order", "sort_order >= 0");
            table.HasCheckConstraint("ck_product_external_reference_url", "length(btrim(url)) > 0");
        });
        builder.HasKey(x => x.Id).HasName("pk_product_external_reference");
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.ProductCatalogItemId).HasColumnName("product_catalog_item_id").IsRequired();
        builder.Property(x => x.Url).HasColumnName("url").HasColumnType("text").IsRequired();
        builder.Property(x => x.SortOrder).HasColumnName("sort_order").HasDefaultValue(0).IsRequired();
        builder.HasIndex(x => new { x.ProductCatalogItemId, x.CompanyId, x.SortOrder, x.Id })
            .HasDatabaseName("ix_product_external_reference_product_order");
    }
}
