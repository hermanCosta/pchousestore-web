using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Configurations;

public sealed class FinancialReconciliationRunRecordConfiguration : IEntityTypeConfiguration<FinancialReconciliationRunRecord>
{
    public void Configure(EntityTypeBuilder<FinancialReconciliationRunRecord> builder)
    {
        builder.ToTable("financial_reconciliation_run", table =>
        {
            table.HasCheckConstraint("ck_financial_reconciliation_run_trigger", "trigger IN ('MANUAL', 'SCHEDULED')");
            table.HasCheckConstraint("ck_financial_reconciliation_run_initiator", "(initiator_type = 'EMPLOYEE' AND initiated_by_employee_id IS NOT NULL) OR (initiator_type = 'SYSTEM' AND initiated_by_employee_id IS NULL)");
            table.HasCheckConstraint("ck_financial_reconciliation_run_status", "status IN ('RUNNING', 'PASSED', 'FAILED', 'INCOMPLETE')");
            table.HasCheckConstraint("ck_financial_reconciliation_run_completion", "(status = 'RUNNING' AND completed_at IS NULL) OR (status <> 'RUNNING' AND completed_at IS NOT NULL)");
            table.HasCheckConstraint("ck_financial_reconciliation_run_counts", "error_count >= 0 AND warning_count >= 0 AND info_count >= 0");
            table.HasCheckConstraint("ck_financial_reconciliation_run_scope", "jsonb_typeof(scope_json) = 'object'");
            table.HasCheckConstraint("ck_financial_reconciliation_run_check_version", "length(btrim(check_set_version)) > 0");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.Id, x.CompanyId, x.ShopId })
            .HasName("ak_financial_reconciliation_run_id_scope");
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.ShopId).HasColumnName("shop_id").IsRequired();
        builder.Property(x => x.BusinessDate).HasColumnName("business_date").HasColumnType("date").IsRequired();
        builder.Property(x => x.Trigger).HasColumnName("trigger").HasMaxLength(16).IsRequired();
        builder.Property(x => x.InitiatorType).HasColumnName("initiator_type").HasMaxLength(16).IsRequired();
        builder.Property(x => x.InitiatedByEmployeeId).HasColumnName("initiated_by_employee_id");
        builder.Property(x => x.CheckSetVersion).HasColumnName("check_set_version").HasMaxLength(32).IsRequired();
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(16).IsRequired();
        builder.Property(x => x.StartedAt).HasColumnName("started_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.CompletedAt).HasColumnName("completed_at").HasColumnType("timestamp with time zone");
        builder.Property(x => x.ErrorCount).HasColumnName("error_count").IsRequired();
        builder.Property(x => x.WarningCount).HasColumnName("warning_count").IsRequired();
        builder.Property(x => x.InfoCount).HasColumnName("info_count").IsRequired();
        builder.Property(x => x.ScopeJson).HasColumnName("scope_json").HasColumnType("jsonb").HasDefaultValueSql("'{}'::jsonb").IsRequired();

        builder.HasIndex(x => new { x.CompanyId, x.ShopId, x.BusinessDate, x.StartedAt, x.Id })
            .IsDescending(false, false, false, true, true)
            .HasDatabaseName("ix_financial_reconciliation_run_scope_started");
        builder.HasIndex(x => new { x.ShopId, x.CompanyId })
            .HasDatabaseName("ix_financial_reconciliation_run_shop_id_company_id");
        builder.HasIndex(x => new { x.InitiatedByEmployeeId, x.CompanyId })
            .HasDatabaseName("ix_financial_reconciliation_run_initiated_by_employee_id_company_id");
        builder.HasIndex(x => new { x.ShopId, x.Status, x.StartedAt })
            .HasDatabaseName("ix_financial_reconciliation_run_shop_status_started");

        builder.HasOne<ShopRecord>().WithMany()
            .HasForeignKey(x => new { x.ShopId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_financial_reconciliation_run_shop_company")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<EmployeeRecord>().WithMany()
            .HasForeignKey(x => new { x.InitiatedByEmployeeId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_financial_reconciliation_run_employee_company")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class FinancialReconciliationFindingRecordConfiguration : IEntityTypeConfiguration<FinancialReconciliationFindingRecord>
{
    public void Configure(EntityTypeBuilder<FinancialReconciliationFindingRecord> builder)
    {
        builder.ToTable("financial_reconciliation_finding", table =>
        {
            table.HasCheckConstraint("ck_financial_reconciliation_finding_severity", "severity IN ('ERROR', 'WARNING', 'INFO')");
            table.HasCheckConstraint("ck_financial_reconciliation_finding_measurement", "((expected_amount IS NOT NULL AND observed_amount IS NOT NULL AND expected_quantity IS NULL AND observed_quantity IS NULL AND currency_code = 'EUR') OR (expected_amount IS NULL AND observed_amount IS NULL AND expected_quantity IS NOT NULL AND observed_quantity IS NOT NULL AND expected_quantity >= 0 AND observed_quantity >= 0 AND currency_code IS NULL))");
            table.HasCheckConstraint("ck_financial_reconciliation_finding_expected_amount", "expected_amount IS NULL OR abs(expected_amount) < 100000000000000000");
            table.HasCheckConstraint("ck_financial_reconciliation_finding_observed_amount", "observed_amount IS NULL OR abs(observed_amount) < 100000000000000000");
            table.HasCheckConstraint("ck_financial_reconciliation_finding_sources", "jsonb_typeof(source_references_json) = 'array'");
            table.HasCheckConstraint("ck_financial_reconciliation_finding_text", "length(btrim(check_code)) > 0 AND length(btrim(aggregate_type)) > 0 AND length(btrim(aggregate_id)) > 0 AND length(btrim(message)) > 0");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.RunId).HasColumnName("run_id").IsRequired();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.ShopId).HasColumnName("shop_id").IsRequired();
        builder.Property(x => x.CheckCode).HasColumnName("check_code").HasMaxLength(80).IsRequired();
        builder.Property(x => x.Severity).HasColumnName("severity").HasMaxLength(16).IsRequired();
        builder.Property(x => x.AggregateType).HasColumnName("aggregate_type").HasMaxLength(40).IsRequired();
        builder.Property(x => x.AggregateId).HasColumnName("aggregate_id").HasMaxLength(128).IsRequired();
        builder.Property(x => x.ExpectedAmount).HasColumnName("expected_amount").HasColumnType("numeric(19,2)");
        builder.Property(x => x.ObservedAmount).HasColumnName("observed_amount").HasColumnType("numeric(19,2)");
        builder.Property(x => x.ExpectedQuantity).HasColumnName("expected_quantity").HasColumnType("bigint");
        builder.Property(x => x.ObservedQuantity).HasColumnName("observed_quantity").HasColumnType("bigint");
        builder.Property(x => x.CurrencyCode).HasColumnName("currency_code").HasColumnType("character(3)").HasDefaultValue("EUR");
        builder.Property(x => x.Message).HasColumnName("message").HasColumnType("text").IsRequired();
        builder.Property(x => x.SourceReferencesJson).HasColumnName("source_references_json").HasColumnType("jsonb").HasDefaultValueSql("'[]'::jsonb").IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").IsRequired();

        builder.HasIndex(x => new { x.RunId, x.Severity, x.Id })
            .HasDatabaseName("ix_financial_reconciliation_finding_run_severity");
        builder.HasIndex(x => new { x.RunId, x.CompanyId, x.ShopId })
            .HasDatabaseName("ix_financial_reconciliation_finding_run_id_company_id_shop_id");
        builder.HasIndex(x => new { x.CompanyId, x.ShopId, x.AggregateType, x.AggregateId })
            .HasDatabaseName("ix_financial_reconciliation_finding_aggregate");

        builder.HasOne<FinancialReconciliationRunRecord>().WithMany()
            .HasForeignKey(x => new { x.RunId, x.CompanyId, x.ShopId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId, x.ShopId })
            .HasConstraintName("fk_financial_reconciliation_finding_run_scope")
            .OnDelete(DeleteBehavior.Restrict);
    }
}
