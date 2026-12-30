using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Configurations;

public sealed class RefurbishedUnitEventRecordConfiguration : IEntityTypeConfiguration<RefurbishedUnitEventRecord>
{
    public void Configure(EntityTypeBuilder<RefurbishedUnitEventRecord> builder)
    {
        builder.ToTable("refurbished_unit_event", table =>
        {
            table.HasCheckConstraint("ck_refurbished_unit_event_type", "event_type IN ('REGISTERED', 'FIELD_CORRECTED', 'DISPOSED')");
            table.HasCheckConstraint("ck_refurbished_unit_event_reason", "length(btrim(reason)) BETWEEN 1 AND 500");
            table.HasCheckConstraint("ck_refurbished_unit_event_before_json", "before_json IS NULL OR jsonb_typeof(before_json) IS NOT NULL");
            table.HasCheckConstraint("ck_refurbished_unit_event_after_json", "after_json IS NULL OR jsonb_typeof(after_json) IS NOT NULL");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.Id, x.CompanyId }).HasName("ak_refurbished_unit_event_id_company");
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.RefurbishedUnitId).HasColumnName("refurbished_unit_id").IsRequired();
        builder.Property(x => x.EmployeeId).HasColumnName("employee_id").IsRequired();
        builder.Property(x => x.EventType).HasColumnName("event_type").HasMaxLength(32).IsRequired();
        builder.Property(x => x.OccurredAt).HasColumnName("occurred_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(500).IsRequired();
        builder.Property(x => x.BeforeJson).HasColumnName("before_json").HasColumnType("jsonb");
        builder.Property(x => x.AfterJson).HasColumnName("after_json").HasColumnType("jsonb");
        builder.HasIndex(x => new { x.RefurbishedUnitId, x.OccurredAt, x.Id }).HasDatabaseName("ix_refurbished_unit_event_unit_time");
        builder.HasIndex(x => new { x.EmployeeId, x.CompanyId, x.OccurredAt }).HasDatabaseName("ix_refurbished_unit_event_employee_time");
        builder.HasOne<RefurbishedUnitRecord>().WithMany()
            .HasForeignKey(x => new { x.RefurbishedUnitId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_refurbished_unit_event_unit_company")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<EmployeeRecord>().WithMany()
            .HasForeignKey(x => new { x.EmployeeId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_refurbished_unit_event_employee_company")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class RefurbishedUnitAcquisitionCostHistoryRecordConfiguration : IEntityTypeConfiguration<RefurbishedUnitAcquisitionCostHistoryRecord>
{
    public void Configure(EntityTypeBuilder<RefurbishedUnitAcquisitionCostHistoryRecord> builder)
    {
        builder.ToTable("refurbished_unit_acquisition_cost_history", table =>
        {
            table.HasCheckConstraint("ck_refurbished_unit_acquisition_cost_history_amounts",
                "new_amount >= 0 AND (previous_amount IS NULL OR previous_amount >= 0)");
            table.HasCheckConstraint("ck_refurbished_unit_acquisition_cost_history_reason",
                "previous_amount IS NULL OR (reason IS NOT NULL AND length(btrim(reason)) BETWEEN 1 AND 500)");
        });
        ConfigureHistory(builder);
        builder.HasIndex(x => new { x.RefurbishedUnitId, x.RecordedAt, x.Id })
            .HasDatabaseName("ix_refurbished_unit_acquisition_cost_history_unit_time");
    }

    private static void ConfigureHistory(EntityTypeBuilder<RefurbishedUnitAcquisitionCostHistoryRecord> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.RefurbishedUnitId).HasColumnName("refurbished_unit_id").IsRequired();
        builder.Property(x => x.EmployeeId).HasColumnName("employee_id").IsRequired();
        builder.Property(x => x.PreviousAmount).HasColumnName("previous_amount").HasPrecision(19, 2);
        builder.Property(x => x.NewAmount).HasColumnName("new_amount").HasPrecision(19, 2).IsRequired();
        builder.Property(x => x.RecordedAt).HasColumnName("recorded_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(500);
        builder.HasOne<RefurbishedUnitRecord>().WithMany()
            .HasForeignKey(x => new { x.RefurbishedUnitId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_refurbished_unit_acquisition_cost_history_unit_company")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<EmployeeRecord>().WithMany()
            .HasForeignKey(x => new { x.EmployeeId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_refurbished_unit_acquisition_cost_history_employee_company")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class RefurbishedUnitSalePriceHistoryRecordConfiguration : IEntityTypeConfiguration<RefurbishedUnitSalePriceHistoryRecord>
{
    public void Configure(EntityTypeBuilder<RefurbishedUnitSalePriceHistoryRecord> builder)
    {
        builder.ToTable("refurbished_unit_sale_price_history", table =>
        {
            table.HasCheckConstraint("ck_refurbished_unit_sale_price_history_amounts",
                "new_amount >= 0 AND (previous_amount IS NULL OR previous_amount >= 0)");
            table.HasCheckConstraint("ck_refurbished_unit_sale_price_history_reason",
                "previous_amount IS NULL OR length(btrim(reason)) BETWEEN 1 AND 500");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.RefurbishedUnitId).HasColumnName("refurbished_unit_id").IsRequired();
        builder.Property(x => x.EmployeeId).HasColumnName("employee_id").IsRequired();
        builder.Property(x => x.PreviousAmount).HasColumnName("previous_amount").HasPrecision(19, 2);
        builder.Property(x => x.NewAmount).HasColumnName("new_amount").HasPrecision(19, 2).IsRequired();
        builder.Property(x => x.RecordedAt).HasColumnName("recorded_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(500);
        builder.HasIndex(x => new { x.RefurbishedUnitId, x.RecordedAt, x.Id })
            .HasDatabaseName("ix_refurbished_unit_sale_price_history_unit_time");
        builder.HasOne<RefurbishedUnitRecord>().WithMany()
            .HasForeignKey(x => new { x.RefurbishedUnitId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_refurbished_unit_sale_price_history_unit_company")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<EmployeeRecord>().WithMany()
            .HasForeignKey(x => new { x.EmployeeId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_refurbished_unit_sale_price_history_employee_company")
            .OnDelete(DeleteBehavior.Restrict);
    }
}
