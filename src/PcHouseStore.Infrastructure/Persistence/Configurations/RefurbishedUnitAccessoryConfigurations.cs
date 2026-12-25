using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Configurations;

public sealed class RefurbishedUnitAccessoryRecordConfiguration : IEntityTypeConfiguration<RefurbishedUnitAccessoryRecord>
{
    public void Configure(EntityTypeBuilder<RefurbishedUnitAccessoryRecord> builder)
    {
        builder.ToTable("refurbished_unit_accessory", table =>
        {
            table.HasCheckConstraint("ck_refurbished_unit_accessory_status", "status IN ('INCLUDED', 'MISSING')");
            table.HasCheckConstraint("ck_refurbished_unit_accessory_name", "length(btrim(name)) BETWEEN 1 AND 160");
            table.HasCheckConstraint("ck_refurbished_unit_accessory_display_order", "display_order >= 0");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.Id, x.CompanyId }).HasName("ak_refurbished_unit_accessory_id_company");
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.RefurbishedUnitId).HasColumnName("refurbished_unit_id").IsRequired();
        builder.Property(x => x.Name).HasColumnName("name").HasMaxLength(160).IsRequired();
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(16).HasDefaultValue("INCLUDED").IsRequired();
        builder.Property(x => x.Notes).HasColumnName("notes").HasColumnType("text");
        builder.Property(x => x.DisplayOrder).HasColumnName("display_order").HasDefaultValue(0).IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamp with time zone").IsRequired();

        builder.HasIndex(x => new { x.RefurbishedUnitId, x.DisplayOrder, x.Id })
            .HasDatabaseName("ix_refurbished_unit_accessory_unit_order");
        builder.HasIndex(x => new { x.RefurbishedUnitId, x.Name }).IsUnique()
            .HasDatabaseName("uq_refurbished_unit_accessory_unit_name");

        builder.HasOne<RefurbishedUnitRecord>().WithMany()
            .HasForeignKey(x => new { x.RefurbishedUnitId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_refurbished_unit_accessory_unit_company")
            .OnDelete(DeleteBehavior.Restrict);
    }
}
