using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Configurations;

public sealed class StoredImageRecordConfiguration : IEntityTypeConfiguration<StoredImageRecord>
{
    public void Configure(EntityTypeBuilder<StoredImageRecord> builder)
    {
        builder.ToTable("stored_image", table =>
        {
            table.HasCheckConstraint("ck_stored_image_content_type", "content_type IN ('image/jpeg', 'image/png', 'image/webp')");
            table.HasCheckConstraint("ck_stored_image_length", "length_bytes BETWEEN 1 AND 5242880 AND length(content) = length_bytes");
            table.HasCheckConstraint("ck_stored_image_sha256", "octet_length(sha256) = 32");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.Id, x.CompanyId }).HasName("ak_stored_image_id_company");
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.ContentType).HasColumnName("content_type").HasMaxLength(32).IsRequired();
        builder.Property(x => x.Content).HasColumnName("content").HasColumnType("bytea").IsRequired();
        builder.Property(x => x.Sha256).HasColumnName("sha256").HasColumnType("bytea").IsRequired();
        builder.Property(x => x.LengthBytes).HasColumnName("length_bytes").IsRequired();
        builder.Property(x => x.UploadedByEmployeeId).HasColumnName("uploaded_by_employee_id").IsRequired();
        builder.Property(x => x.UploadedAt).HasColumnName("uploaded_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.HasIndex(x => new { x.CompanyId, x.Sha256 }).HasDatabaseName("ix_stored_image_company_sha256");
        builder.HasOne<CompanyRecord>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<EmployeeRecord>().WithMany()
            .HasForeignKey(x => new { x.UploadedByEmployeeId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_stored_image_uploaded_by_employee_company")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class RefurbishedUnitImageRecordConfiguration : IEntityTypeConfiguration<RefurbishedUnitImageRecord>
{
    public void Configure(EntityTypeBuilder<RefurbishedUnitImageRecord> builder)
    {
        builder.ToTable("refurbished_unit_image", table =>
        {
            table.HasCheckConstraint("ck_refurbished_unit_image_display_order", "display_order >= 0");
            table.HasCheckConstraint(
                "ck_refurbished_unit_image_distinct_representations",
                "original_stored_image_id <> processed_stored_image_id");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.Id, x.CompanyId }).HasName("ak_refurbished_unit_image_id_company");
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.RefurbishedUnitId).HasColumnName("refurbished_unit_id").IsRequired();
        builder.Property(x => x.OriginalStoredImageId).HasColumnName("original_stored_image_id").IsRequired();
        builder.Property(x => x.ProcessedStoredImageId).HasColumnName("processed_stored_image_id").IsRequired();
        builder.Property(x => x.DisplayOrder).HasColumnName("display_order").HasDefaultValue(0).IsRequired();
        builder.Property(x => x.AddedAt).HasColumnName("added_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.HasIndex(x => new { x.RefurbishedUnitId, x.DisplayOrder, x.Id })
            .HasDatabaseName("ix_refurbished_unit_image_unit_order");
        builder.HasIndex(x => x.OriginalStoredImageId).IsUnique()
            .HasDatabaseName("uq_refurbished_unit_image_original_stored_image");
        builder.HasIndex(x => x.ProcessedStoredImageId).IsUnique()
            .HasDatabaseName("uq_refurbished_unit_image_processed_stored_image");
        builder.HasOne<RefurbishedUnitRecord>().WithMany()
            .HasForeignKey(x => new { x.RefurbishedUnitId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_refurbished_unit_image_unit_company")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StoredImageRecord>().WithMany()
            .HasForeignKey(x => new { x.OriginalStoredImageId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_refurbished_unit_image_original_stored_image_company")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StoredImageRecord>().WithMany()
            .HasForeignKey(x => new { x.ProcessedStoredImageId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_refurbished_unit_image_processed_stored_image_company")
            .OnDelete(DeleteBehavior.Restrict);
    }
}
