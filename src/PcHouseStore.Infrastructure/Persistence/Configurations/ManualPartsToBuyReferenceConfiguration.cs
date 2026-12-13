using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Configurations;

public sealed class ManualPartsToBuyReferenceRecordConfiguration : IEntityTypeConfiguration<ManualPartsToBuyReferenceRecord>
{
    public void Configure(EntityTypeBuilder<ManualPartsToBuyReferenceRecord> builder)
    {
        builder.ToTable("manual_part_to_buy_reference", table =>
        {
            table.HasCheckConstraint("ck_manual_part_to_buy_reference_sort_order", "sort_order >= 0");
            table.HasCheckConstraint("ck_manual_part_to_buy_reference_url", "length(btrim(url)) > 0");
        });
        builder.HasKey(x => x.Id).HasName("pk_manual_part_to_buy_reference");
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.ShopId).HasColumnName("shop_id").IsRequired();
        builder.Property(x => x.ManualPartToBuyId).HasColumnName("manual_part_to_buy_id").IsRequired();
        builder.Property(x => x.Url).HasColumnName("url").HasColumnType("text").IsRequired();
        builder.Property(x => x.SortOrder).HasColumnName("sort_order").HasDefaultValue(0).IsRequired();
        builder.HasIndex(x => new { x.ManualPartToBuyId, x.ShopId, x.CompanyId, x.SortOrder, x.Id })
            .HasDatabaseName("ix_manual_part_to_buy_reference_entry_order");
    }
}
