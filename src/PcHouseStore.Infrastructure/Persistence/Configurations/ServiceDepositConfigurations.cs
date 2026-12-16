using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Configurations;

public sealed class ServiceDepositRecordConfiguration : IEntityTypeConfiguration<ServiceDepositRecord>
{
    public void Configure(EntityTypeBuilder<ServiceDepositRecord> builder)
    {
        builder.ToTable("service_deposit", table =>
        {
            table.HasCheckConstraint(
                "ck_service_deposit_purpose",
                "purpose IN ('PARTS_PREORDER', 'BOOKING_ADVANCE', 'SECURITY', 'OTHER')");
            table.HasCheckConstraint(
                "ck_service_deposit_status",
                "status IN ('OPEN', 'PARTIALLY_FUNDED', 'HELD', 'PARTIALLY_DISPOSED', 'CLOSED')");
            table.HasCheckConstraint(
                "ck_service_deposit_target_amount",
                "target_amount > 0");
            table.HasCheckConstraint(
                "ck_service_deposit_terms_snapshot",
                "length(btrim(terms_snapshot)) > 0");
            table.HasCheckConstraint(
                "ck_service_deposit_available_held",
                "available_held >= 0");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.Id, x.CompanyId })
            .HasName("ak_service_deposit_id_company");
        builder.HasAlternateKey(x => new { x.Id, x.ServiceOrderId })
            .HasName("ak_service_deposit_id_order");
        builder.HasAlternateKey(x => new { x.Id, x.ServiceOrderId, x.CompanyId })
            .HasName("ak_service_deposit_id_order_company");

        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.OriginShopId).HasColumnName("origin_shop_id").IsRequired();
        builder.Property(x => x.ShopId).HasColumnName("shop_id").IsRequired();
        builder.Property(x => x.ServiceOrderId).HasColumnName("service_order_id").IsRequired();
        builder.Property(x => x.Purpose).HasColumnName("purpose").HasMaxLength(32).IsRequired();
        builder.Property(x => x.CurrencyCode).HasColumnName("currency_code").HasColumnType("character(3)").HasDefaultValue("EUR").IsRequired();
        builder.Property(x => x.TargetAmount).HasColumnName("target_amount").HasColumnType("numeric(19,2)").IsRequired();
        builder.Property(x => x.AvailableHeld).HasColumnName("available_held").HasColumnType("numeric(19,2)").HasDefaultValue(0m).IsRequired();
        builder.Property(x => x.ValidUntil).HasColumnName("valid_until").HasColumnType("timestamp with time zone");
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(24).HasDefaultValue("OPEN").IsRequired();
        builder.Property(x => x.ReviewRequired).HasColumnName("review_required").HasDefaultValue(false).IsRequired();
        builder.Property(x => x.TermsSnapshot).HasColumnName("terms_snapshot").HasColumnType("text").IsRequired();
        builder.Property(x => x.Notes).HasColumnName("notes").HasColumnType("text");
        builder.Property(x => x.CreatedByEmployeeId).HasColumnName("created_by_employee_id").IsRequired();

        builder.HasOne<ServiceOrderRecord>().WithMany()
            .HasForeignKey(x => new { x.ServiceOrderId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ShopRecord>().WithMany()
            .HasForeignKey(x => new { x.OriginShopId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ShopRecord>().WithMany()
            .HasForeignKey(x => new { x.ShopId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<EmployeeRecord>().WithMany()
            .HasForeignKey(x => new { x.CreatedByEmployeeId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class DepositApplicationRecordConfiguration : IEntityTypeConfiguration<DepositApplicationRecord>
{
    public void Configure(EntityTypeBuilder<DepositApplicationRecord> builder)
    {
        builder.ToTable("deposit_application", table =>
        {
            table.HasCheckConstraint(
                "ck_deposit_application_amount_positive",
                "amount_applied > 0");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.Id, x.ServiceOrderId })
            .HasName("ak_deposit_application_id_order");
        builder.HasAlternateKey(x => new { x.Id, x.ServiceOrderId, x.CompanyId, x.ShopId })
            .HasName("ak_deposit_application_id_order_company_shop");
        builder.HasAlternateKey(x => new { x.Id, x.ServiceDepositId, x.ServiceOrderId, x.CompanyId })
            .HasName("ak_deposit_application_id_deposit_order_company");
        builder.HasAlternateKey(x => new { x.Id, x.ServiceDepositId, x.ServiceOrderId, x.CompanyId, x.ShopId })
            .HasName("ak_deposit_application_id_deposit_order_company_shop");

        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.ShopId).HasColumnName("shop_id").IsRequired();
        builder.Property(x => x.ServiceDepositId).HasColumnName("service_deposit_id").IsRequired();
        builder.Property(x => x.ServiceOrderId).HasColumnName("service_order_id").IsRequired();
        builder.Property(x => x.ServiceOrderItemId).HasColumnName("service_order_item_id");
        builder.Property(x => x.AmountApplied).HasColumnName("amount_applied").HasColumnType("numeric(19,2)").IsRequired();
        builder.Property(x => x.EmployeeId).HasColumnName("employee_id").IsRequired();
        builder.Property(x => x.AppliedAt).HasColumnName("applied_at").HasColumnType("timestamp with time zone").IsRequired();

        builder.HasIndex(x => new { x.ServiceDepositId, x.ServiceOrderId, x.CompanyId })
            .HasDatabaseName("ix_deposit_application_deposit_order_company");
        builder.HasIndex(x => new { x.ServiceOrderId, x.CompanyId })
            .HasDatabaseName("ix_deposit_application_order_company");
        builder.HasIndex(x => new { x.ShopId, x.CompanyId })
            .HasDatabaseName("ix_deposit_application_shop_company");
        builder.HasIndex(x => new { x.EmployeeId, x.CompanyId })
            .HasDatabaseName("ix_deposit_application_employee_company");
        builder.HasIndex(x => new { x.ServiceOrderItemId, x.ServiceOrderId })
            .HasFilter("service_order_item_id IS NOT NULL")
            .HasDatabaseName("ix_deposit_application_item_order");

        builder.HasOne<ServiceDepositRecord>().WithMany()
            .HasForeignKey(x => new { x.ServiceDepositId, x.ServiceOrderId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.ServiceOrderId, x.CompanyId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ServiceOrderRecord>().WithMany()
            .HasForeignKey(x => new { x.ServiceOrderId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ShopRecord>().WithMany()
            .HasForeignKey(x => new { x.ShopId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ServiceOrderItemRecord>().WithMany()
            .HasForeignKey(x => new { x.ServiceOrderItemId, x.ServiceOrderId })
            .HasPrincipalKey(x => new { x.Id, x.ServiceOrderId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<EmployeeRecord>().WithMany()
            .HasForeignKey(x => new { x.EmployeeId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class ServiceDepositEventRecordConfiguration : IEntityTypeConfiguration<ServiceDepositEventRecord>
{
    public void Configure(EntityTypeBuilder<ServiceDepositEventRecord> builder)
    {
        builder.ToTable("service_deposit_event", table =>
        {
            table.HasCheckConstraint(
                "ck_service_deposit_event_type",
                "event_type IN ('RECEIVED', 'APPLIED', 'REFUNDED', 'FORFEITED', 'RELEASED')");
            table.HasCheckConstraint(
                "ck_service_deposit_event_amount",
                "amount >= 0");
            table.HasCheckConstraint(
                "ck_service_deposit_event_source",
                "((event_type IN ('RECEIVED', 'REFUNDED') AND payment_transaction_id IS NOT NULL AND deposit_application_id IS NULL AND amount > 0) OR " +
                "(event_type = 'APPLIED' AND payment_transaction_id IS NULL AND deposit_application_id IS NOT NULL AND amount > 0) OR " +
                "(event_type = 'FORFEITED' AND payment_transaction_id IS NULL AND deposit_application_id IS NULL AND amount > 0) OR " +
                "(event_type = 'RELEASED' AND payment_transaction_id IS NULL AND deposit_application_id IS NULL AND amount = 0))");
            table.HasCheckConstraint(
                "ck_service_deposit_event_forfeiture_evidence",
                "event_type <> 'FORFEITED' OR " +
                "(COALESCE(length(btrim(reason)), 0) > 0 AND " +
                "COALESCE(length(btrim(terms_snapshot)), 0) > 0 AND " +
                "COALESCE(length(btrim(evidence_reference)), 0) > 0)");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new
        { x.Id, x.ServiceDepositId, x.ServiceOrderId, x.CompanyId, x.ShopId })
            .HasName("ak_service_deposit_event_id_deposit_order_company_shop");

        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.ServiceDepositId).HasColumnName("service_deposit_id").IsRequired();
        builder.Property(x => x.ServiceOrderId).HasColumnName("service_order_id").IsRequired();
        builder.Property(x => x.ShopId).HasColumnName("shop_id").IsRequired();
        builder.Property(x => x.EmployeeId).HasColumnName("employee_id").IsRequired();
        builder.Property(x => x.EventType).HasColumnName("event_type").HasMaxLength(16).IsRequired();
        builder.Property(x => x.Amount).HasColumnName("amount").HasColumnType("numeric(19,2)").IsRequired();
        builder.Property(x => x.PaymentTransactionId).HasColumnName("payment_transaction_id");
        builder.Property(x => x.DepositApplicationId).HasColumnName("deposit_application_id");
        builder.Property(x => x.Reason).HasColumnName("reason").HasColumnType("text");
        builder.Property(x => x.TermsSnapshot).HasColumnName("terms_snapshot").HasColumnType("text");
        builder.Property(x => x.EvidenceReference).HasColumnName("evidence_reference").HasColumnType("text");
        builder.Property(x => x.OccurredAt).HasColumnName("occurred_at").HasColumnType("timestamp with time zone").IsRequired();

        builder.HasIndex(x => new { x.DepositApplicationId, x.ServiceDepositId, x.ServiceOrderId, x.CompanyId, x.ShopId })
            .HasDatabaseName("ix_service_deposit_event_application_scope");
        builder.HasIndex(x => new { x.EmployeeId, x.CompanyId })
            .HasDatabaseName("ix_service_deposit_event_employee_company");
        builder.HasIndex(x => new { x.PaymentTransactionId, x.CompanyId })
            .HasDatabaseName("ix_service_deposit_event_payment_company");
        builder.HasIndex(x => new { x.ServiceDepositId, x.ServiceOrderId, x.CompanyId })
            .HasDatabaseName("ix_service_deposit_event_deposit_scope");
        builder.HasIndex(x => new { x.ServiceDepositId, x.OccurredAt, x.Id })
            .HasDatabaseName("ix_service_deposit_event_deposit_occurred");
        builder.HasIndex(x => new { x.ServiceOrderId, x.CompanyId, x.OccurredAt, x.Id })
            .HasDatabaseName("ix_service_deposit_event_order_occurred");
        builder.HasIndex(x => new { x.ShopId, x.CompanyId, x.OccurredAt })
            .HasDatabaseName("ix_service_deposit_event_shop_occurred");
        builder.HasIndex(x => x.PaymentTransactionId)
            .IsUnique()
            .HasFilter("payment_transaction_id IS NOT NULL")
            .HasDatabaseName("uq_service_deposit_event_payment_source");
        builder.HasIndex(x => x.DepositApplicationId)
            .IsUnique()
            .HasFilter("deposit_application_id IS NOT NULL")
            .HasDatabaseName("uq_service_deposit_event_application_source");

        builder.HasOne<ServiceDepositRecord>().WithMany()
            .HasForeignKey(x => new { x.ServiceDepositId, x.ServiceOrderId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.ServiceOrderId, x.CompanyId })
            .HasConstraintName("fk_service_deposit_event_deposit_scope")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ServiceOrderRecord>().WithMany()
            .HasForeignKey(x => new { x.ServiceOrderId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_service_deposit_event_order_company")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ShopRecord>().WithMany()
            .HasForeignKey(x => new { x.ShopId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_service_deposit_event_shop_company")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<EmployeeRecord>().WithMany()
            .HasForeignKey(x => new { x.EmployeeId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_service_deposit_event_employee_company")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<PaymentTransactionRecord>().WithMany()
            .HasForeignKey(x => new { x.PaymentTransactionId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_service_deposit_event_payment_company")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<DepositApplicationRecord>().WithMany()
            .HasForeignKey(x => new
            { x.DepositApplicationId, x.ServiceDepositId, x.ServiceOrderId, x.CompanyId, x.ShopId })
            .HasPrincipalKey(x => new
            { x.Id, x.ServiceDepositId, x.ServiceOrderId, x.CompanyId, x.ShopId })
            .HasConstraintName("fk_service_deposit_event_application_scope")
            .OnDelete(DeleteBehavior.Restrict);
    }
}
