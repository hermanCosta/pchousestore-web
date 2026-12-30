using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Configurations;

public sealed class RefurbishedUnitInspectionRecordConfiguration : IEntityTypeConfiguration<RefurbishedUnitInspectionRecord>
{
    public void Configure(EntityTypeBuilder<RefurbishedUnitInspectionRecord> builder)
    {
        builder.ToTable("refurbished_unit_inspection", table =>
        {
            table.HasCheckConstraint("ck_refurbished_unit_inspection_functional_status",
                "functional_test_status IN ('NOT_TESTED', 'IN_PROGRESS', 'PASSED', 'FAILED')");
            table.HasCheckConstraint("ck_refurbished_unit_inspection_checklist_version",
                "length(btrim(checklist_version)) BETWEEN 1 AND 80");
            table.HasCheckConstraint("ck_refurbished_unit_inspection_required_items_json",
                "jsonb_typeof(required_item_configuration_snapshot_json) = 'array'");
            table.HasCheckConstraint("ck_refurbished_unit_inspection_results_json",
                "jsonb_typeof(checklist_results_json) = 'array'");
            table.HasCheckConstraint("ck_refurbished_unit_inspection_missing_accessories_json",
                "jsonb_typeof(missing_accessories_json) = 'array'");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.Id, x.CompanyId }).HasName("ak_refurbished_unit_inspection_id_company");
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.RefurbishedUnitId).HasColumnName("refurbished_unit_id").IsRequired();
        builder.Property(x => x.ShopId).HasColumnName("shop_id").IsRequired();
        builder.Property(x => x.EmployeeId).HasColumnName("employee_id").IsRequired();
        builder.Property(x => x.ConditionGradeId).HasColumnName("condition_grade_id").IsRequired();
        builder.Property(x => x.FunctionalTestStatus).HasColumnName("functional_test_status").HasMaxLength(24).IsRequired();
        builder.Property(x => x.ChecklistVersion).HasColumnName("checklist_version").HasMaxLength(80).IsRequired();
        builder.Property(x => x.RequiredItemConfigurationSnapshotJson).HasColumnName("required_item_configuration_snapshot_json").HasColumnType("jsonb").IsRequired();
        builder.Property(x => x.ChecklistResultsJson).HasColumnName("checklist_results_json").HasColumnType("jsonb").IsRequired();
        builder.Property(x => x.KnownCosmeticDefects).HasColumnName("known_cosmetic_defects").HasColumnType("text").IsRequired();
        builder.Property(x => x.MissingAccessoriesJson).HasColumnName("missing_accessories_json").HasColumnType("jsonb").IsRequired();
        builder.Property(x => x.InspectedAt).HasColumnName("inspected_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.Notes).HasColumnName("notes").HasColumnType("text");

        builder.HasIndex(x => new { x.RefurbishedUnitId, x.InspectedAt, x.Id })
            .IsDescending(false, true, true)
            .HasDatabaseName("ix_refurbished_unit_inspection_unit_time");
        builder.HasIndex(x => new { x.ShopId, x.CompanyId, x.InspectedAt })
            .HasDatabaseName("ix_refurbished_unit_inspection_shop_time");

        builder.HasOne<RefurbishedUnitRecord>().WithMany()
            .HasForeignKey(x => new { x.RefurbishedUnitId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_refurbished_unit_inspection_unit_company")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ShopRecord>().WithMany()
            .HasForeignKey(x => new { x.ShopId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_refurbished_unit_inspection_shop_company")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<EmployeeRecord>().WithMany()
            .HasForeignKey(x => new { x.EmployeeId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_refurbished_unit_inspection_employee_company")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<RefurbishedConditionGradeRecord>().WithMany()
            .HasForeignKey(x => new { x.ConditionGradeId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_refurbished_unit_inspection_grade_company")
            .OnDelete(DeleteBehavior.Restrict);
    }
}
