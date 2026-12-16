using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Configurations;

public sealed class DailyClosingRecordConfiguration : IEntityTypeConfiguration<DailyClosingRecord>
{
    public void Configure(EntityTypeBuilder<DailyClosingRecord> builder)
    {
        builder.ToTable("daily_closing", table =>
        {
            table.HasCheckConstraint(
                "ck_daily_closing_status_snapshot",
                "(status = 'OPEN' AND expected_cash IS NULL AND counted_cash IS NULL AND cash_variance IS NULL AND variance_reason IS NULL AND closed_by_employee_id IS NULL AND closed_at IS NULL) OR " +
                "(status = 'CLOSED' AND expected_cash IS NOT NULL AND counted_cash IS NOT NULL AND cash_variance IS NOT NULL AND closed_by_employee_id IS NOT NULL AND closed_at IS NOT NULL AND cash_variance = counted_cash - expected_cash AND (cash_variance = 0 OR COALESCE(length(btrim(variance_reason)), 0) > 0))");
            table.HasCheckConstraint("ck_daily_closing_opening_float", "opening_float >= 0");
            table.HasCheckConstraint("ck_daily_closing_cash_values", "(expected_cash IS NULL OR expected_cash >= 0) AND (counted_cash IS NULL OR counted_cash >= 0)");
            table.HasCheckConstraint("ck_daily_closing_currency", "currency_code = 'EUR'");
            table.HasCheckConstraint("ck_daily_closing_status", "status IN ('OPEN', 'CLOSED')");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.Id, x.ShopId, x.CompanyId })
            .HasName("ak_daily_closing_id_shop_company");
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.ShopId).HasColumnName("shop_id").IsRequired();
        builder.Property(x => x.BusinessDate).HasColumnName("business_date").HasColumnType("date").IsRequired();
        builder.Property(x => x.CurrencyCode).HasColumnName("currency_code").HasColumnType("character(3)").HasMaxLength(3).HasDefaultValue("EUR").IsRequired();
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(16).IsRequired();
        builder.Property(x => x.OpeningFloat).HasColumnName("opening_float").HasColumnType("numeric(19,2)").IsRequired();
        builder.Property(x => x.ExpectedCash).HasColumnName("expected_cash").HasColumnType("numeric(19,2)");
        builder.Property(x => x.CountedCash).HasColumnName("counted_cash").HasColumnType("numeric(19,2)");
        builder.Property(x => x.CashVariance).HasColumnName("cash_variance").HasColumnType("numeric(19,2)");
        builder.Property(x => x.VarianceReason).HasColumnName("variance_reason").HasColumnType("text");
        builder.Property(x => x.OpenedByEmployeeId).HasColumnName("opened_by_employee_id").IsRequired();
        builder.Property(x => x.OpenedAt).HasColumnName("opened_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.ClosedByEmployeeId).HasColumnName("closed_by_employee_id");
        builder.Property(x => x.ClosedAt).HasColumnName("closed_at").HasColumnType("timestamp with time zone");

        builder.HasIndex(x => new { x.ShopId, x.BusinessDate })
            .IsUnique()
            .HasDatabaseName("uq_daily_closing_shop_business_date");
        builder.HasIndex(x => new { x.CompanyId, x.BusinessDate, x.Status })
            .HasDatabaseName("ix_daily_closing_company_business_date_status");
        builder.HasIndex(x => new { x.ShopId, x.CompanyId })
            .HasDatabaseName("ix_daily_closing_shop_company");
        builder.HasIndex(x => new { x.OpenedByEmployeeId, x.CompanyId })
            .HasDatabaseName("ix_daily_closing_opened_by_employee_company");
        builder.HasIndex(x => new { x.ClosedByEmployeeId, x.CompanyId })
            .HasDatabaseName("ix_daily_closing_closed_by_employee_company");

        builder.HasOne<ShopRecord>().WithMany()
            .HasForeignKey(x => new { x.ShopId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_daily_closing_shop_company")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<EmployeeRecord>().WithMany()
            .HasForeignKey(x => new { x.OpenedByEmployeeId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_daily_closing_opened_by_employee")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<EmployeeRecord>().WithMany()
            .HasForeignKey(x => new { x.ClosedByEmployeeId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_daily_closing_closed_by_employee")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class DailyClosingCashCountRecordConfiguration : IEntityTypeConfiguration<DailyClosingCashCountRecord>
{
    public void Configure(EntityTypeBuilder<DailyClosingCashCountRecord> builder)
    {
        builder.ToTable("daily_closing_cash_count", table =>
        {
            table.HasCheckConstraint(
                "ck_daily_closing_cash_count_denomination",
                "denomination IN (500, 200, 100, 50, 20, 10, 5, 2, 1, 0.50, 0.20, 0.10, 0.05, 0.02, 0.01)");
            table.HasCheckConstraint("ck_daily_closing_cash_count_quantity", "quantity > 0");
            table.HasCheckConstraint("ck_daily_closing_cash_count_subtotal", "subtotal = denomination * quantity");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.ShopId).HasColumnName("shop_id").IsRequired();
        builder.Property(x => x.DailyClosingId).HasColumnName("daily_closing_id").IsRequired();
        builder.Property(x => x.Denomination).HasColumnName("denomination").HasColumnType("numeric(5,2)").IsRequired();
        builder.Property(x => x.Quantity).HasColumnName("quantity").IsRequired();
        builder.Property(x => x.Subtotal).HasColumnName("subtotal").HasColumnType("numeric(19,2)").IsRequired();

        builder.HasIndex(x => new { x.DailyClosingId, x.Denomination })
            .IsUnique()
            .HasDatabaseName("uq_daily_closing_cash_count_denomination");
        builder.HasIndex(x => new { x.DailyClosingId, x.ShopId, x.CompanyId })
            .HasDatabaseName("ix_daily_closing_cash_count_closing_scope");
        builder.HasOne<DailyClosingRecord>().WithMany()
            .HasForeignKey(x => new { x.DailyClosingId, x.ShopId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.ShopId, x.CompanyId })
            .HasConstraintName("fk_daily_closing_cash_count_closing_scope")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class CashMovementRecordConfiguration : IEntityTypeConfiguration<CashMovementRecord>
{
    public void Configure(EntityTypeBuilder<CashMovementRecord> builder)
    {
        builder.ToTable("cash_movement", table =>
        {
            table.HasCheckConstraint(
                "ck_cash_movement_type",
                "movement_type IN ('CASH_IN', 'CASH_OUT', 'SAFE_DROP')");
            table.HasCheckConstraint("ck_cash_movement_amount", "amount > 0");
            table.HasCheckConstraint("ck_cash_movement_reason", "length(btrim(reason)) > 0");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.ShopId).HasColumnName("shop_id").IsRequired();
        builder.Property(x => x.DailyClosingId).HasColumnName("daily_closing_id").IsRequired();
        builder.Property(x => x.EmployeeId).HasColumnName("employee_id").IsRequired();
        builder.Property(x => x.MovementType).HasColumnName("movement_type").HasMaxLength(16).IsRequired();
        builder.Property(x => x.Amount).HasColumnName("amount").HasColumnType("numeric(19,2)").IsRequired();
        builder.Property(x => x.Reason).HasColumnName("reason").HasColumnType("text").IsRequired();
        builder.Property(x => x.OccurredAt).HasColumnName("occurred_at").HasColumnType("timestamp with time zone").IsRequired();

        builder.HasIndex(x => new { x.DailyClosingId, x.OccurredAt, x.Id })
            .HasDatabaseName("ix_cash_movement_closing_occurred");
        builder.HasIndex(x => new { x.DailyClosingId, x.ShopId, x.CompanyId })
            .HasDatabaseName("ix_cash_movement_closing_scope");
        builder.HasIndex(x => new { x.EmployeeId, x.CompanyId })
            .HasDatabaseName("ix_cash_movement_employee_company");
        builder.HasOne<DailyClosingRecord>().WithMany()
            .HasForeignKey(x => new { x.DailyClosingId, x.ShopId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.ShopId, x.CompanyId })
            .HasConstraintName("fk_cash_movement_closing_scope")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<EmployeeRecord>().WithMany()
            .HasForeignKey(x => new { x.EmployeeId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_cash_movement_employee_company")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class DailyClosingCorrectionRecordConfiguration : IEntityTypeConfiguration<DailyClosingCorrectionRecord>
{
    public void Configure(EntityTypeBuilder<DailyClosingCorrectionRecord> builder)
    {
        builder.ToTable("daily_closing_correction", table =>
        {
            table.HasCheckConstraint("ck_daily_closing_correction_amount", "signed_amount <> 0");
            table.HasCheckConstraint("ck_daily_closing_correction_reason", "length(btrim(reason)) > 0");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.ShopId).HasColumnName("shop_id").IsRequired();
        builder.Property(x => x.DailyClosingId).HasColumnName("daily_closing_id").IsRequired();
        builder.Property(x => x.EmployeeId).HasColumnName("employee_id").IsRequired();
        builder.Property(x => x.SignedAmount).HasColumnName("signed_amount").HasColumnType("numeric(19,2)").IsRequired();
        builder.Property(x => x.Reason).HasColumnName("reason").HasColumnType("text").IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").IsRequired();

        builder.HasIndex(x => new { x.DailyClosingId, x.CreatedAt, x.Id })
            .HasDatabaseName("ix_daily_closing_correction_closing_created");
        builder.HasIndex(x => new { x.DailyClosingId, x.ShopId, x.CompanyId })
            .HasDatabaseName("ix_daily_closing_correction_closing_scope");
        builder.HasIndex(x => new { x.EmployeeId, x.CompanyId })
            .HasDatabaseName("ix_daily_closing_correction_employee_company");
        builder.HasOne<DailyClosingRecord>().WithMany()
            .HasForeignKey(x => new { x.DailyClosingId, x.ShopId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.ShopId, x.CompanyId })
            .HasConstraintName("fk_daily_closing_correction_closing_scope")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<EmployeeRecord>().WithMany()
            .HasForeignKey(x => new { x.EmployeeId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_daily_closing_correction_employee_company")
            .OnDelete(DeleteBehavior.Restrict);
    }
}
