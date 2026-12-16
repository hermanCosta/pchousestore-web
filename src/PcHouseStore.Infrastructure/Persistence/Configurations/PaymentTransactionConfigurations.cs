using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Configurations;

public sealed class PaymentTransactionRecordConfiguration : IEntityTypeConfiguration<PaymentTransactionRecord>
{
    public void Configure(EntityTypeBuilder<PaymentTransactionRecord> builder)
    {
        builder.ToTable("payment_transaction", table =>
        {
            table.HasCheckConstraint("ck_payment_transaction_kind",
                "kind IN ('PAYMENT', 'DEPOSIT_RECEIPT', 'REFUND', 'DEPOSIT_REFUND')");
            table.HasCheckConstraint("ck_payment_transaction_status",
                "status IN ('PENDING', 'SETTLED', 'FAILED', 'VOIDED', 'REVERSED')");
            table.HasCheckConstraint("ck_payment_transaction_amount", "amount_applied > 0");
            table.HasCheckConstraint("ck_payment_transaction_currency", "currency_code = 'EUR'");
            table.HasCheckConstraint("ck_payment_transaction_target_xor",
                "num_nonnulls(sale_id, service_order_id, service_deposit_id) = 1");
            table.HasCheckConstraint("ck_payment_transaction_kind_target",
                "((kind IN ('PAYMENT', 'REFUND') AND num_nonnulls(sale_id, service_order_id) = 1 AND service_deposit_id IS NULL) OR " +
                "(kind IN ('DEPOSIT_RECEIPT', 'DEPOSIT_REFUND') AND service_deposit_id IS NOT NULL AND sale_id IS NULL AND service_order_id IS NULL))");
            table.HasCheckConstraint("ck_payment_transaction_original_kind",
                "((kind IN ('PAYMENT', 'DEPOSIT_RECEIPT') AND original_transaction_id IS NULL) OR " +
                "(kind IN ('REFUND', 'DEPOSIT_REFUND') AND original_transaction_id IS NOT NULL))");
            table.HasCheckConstraint("ck_payment_transaction_refund_reason",
                "kind NOT IN ('REFUND', 'DEPOSIT_REFUND') OR COALESCE(length(btrim(reason)), 0) > 0");
            table.HasCheckConstraint("ck_payment_transaction_settled_at",
                "((status IN ('SETTLED', 'REVERSED') AND settled_at IS NOT NULL) OR " +
                "(status IN ('PENDING', 'FAILED', 'VOIDED') AND settled_at IS NULL))");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.Id, x.CompanyId })
            .HasName("ak_payment_transaction_id_company");
        builder.HasIndex(x => new { x.Id, x.ServiceOrderId, x.ShopId, x.CompanyId })
            .IsUnique()
            .HasDatabaseName("uq_payment_transaction_id_order_shop_company");
        builder.HasIndex(x => new { x.Id, x.ServiceDepositId, x.ShopId, x.CompanyId })
            .IsUnique()
            .HasDatabaseName("uq_payment_transaction_id_deposit_shop_company");

        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.ShopId).HasColumnName("shop_id").IsRequired();
        builder.Property(x => x.EmployeeId).HasColumnName("employee_id").IsRequired();
        builder.Property(x => x.SaleId).HasColumnName("sale_id");
        builder.Property(x => x.ServiceOrderId).HasColumnName("service_order_id");
        builder.Property(x => x.ServiceDepositId).HasColumnName("service_deposit_id");
        builder.Property(x => x.Kind).HasColumnName("kind").HasMaxLength(24).IsRequired();
        builder.Property(x => x.AmountApplied).HasColumnName("amount_applied").HasColumnType("numeric(19,2)").IsRequired();
        builder.Property(x => x.CurrencyCode).HasColumnName("currency_code").HasColumnType("character(3)").HasDefaultValue("EUR").IsRequired();
        builder.Property(x => x.CashRoundingAdjustment).HasColumnName("cash_rounding_adjustment").HasColumnType("numeric(19,2)").HasDefaultValue(0m).IsRequired();
        builder.Property(x => x.OriginalTransactionId).HasColumnName("original_transaction_id");
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(16).HasDefaultValue("PENDING").IsRequired();
        builder.Property(x => x.ProviderReference).HasColumnName("provider_reference").HasMaxLength(200);
        builder.Property(x => x.Reason).HasColumnName("reason").HasColumnType("text");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.SettledAt).HasColumnName("settled_at").HasColumnType("timestamp with time zone");

        builder.HasIndex(x => new { x.ShopId, x.CompanyId })
            .HasDatabaseName("ix_payment_transaction_shop_company");
        builder.HasIndex(x => new { x.CompanyId, x.ShopId, x.CreatedAt, x.Id })
            .IsDescending(false, false, true, true)
            .HasDatabaseName("ix_payment_transaction_shop_created");
        builder.HasIndex(x => new { x.SaleId, x.CompanyId, x.Status })
            .HasFilter("sale_id IS NOT NULL")
            .HasDatabaseName("ix_payment_transaction_sale_status");
        builder.HasIndex(x => new { x.ServiceOrderId, x.CompanyId, x.Status })
            .HasFilter("service_order_id IS NOT NULL")
            .HasDatabaseName("ix_payment_transaction_order_status");
        builder.HasIndex(x => new { x.ServiceDepositId, x.CompanyId, x.Status })
            .HasFilter("service_deposit_id IS NOT NULL")
            .HasDatabaseName("ix_payment_transaction_deposit_status");
        builder.HasIndex(x => new { x.OriginalTransactionId, x.CompanyId })
            .HasFilter("original_transaction_id IS NOT NULL")
            .HasDatabaseName("ix_payment_transaction_original_company");
        builder.HasIndex(x => new { x.EmployeeId, x.CompanyId, x.CreatedAt })
            .HasDatabaseName("ix_payment_transaction_employee_created");

        builder.HasOne<ShopRecord>().WithMany()
            .HasForeignKey(x => new { x.ShopId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_payment_transaction_shop_company")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<EmployeeRecord>().WithMany()
            .HasForeignKey(x => new { x.EmployeeId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_payment_transaction_employee_company")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SaleRecord>().WithMany()
            .HasForeignKey(x => new { x.SaleId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_payment_transaction_sale_company")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ServiceOrderRecord>().WithMany()
            .HasForeignKey(x => new { x.ServiceOrderId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_payment_transaction_service_order_company")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ServiceDepositRecord>().WithMany()
            .HasForeignKey(x => new { x.ServiceDepositId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_payment_transaction_service_deposit_company")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<PaymentTransactionRecord>().WithMany()
            .HasForeignKey(x => new { x.OriginalTransactionId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .HasConstraintName("fk_payment_transaction_original_company")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class PaymentAllocationRecordConfiguration : IEntityTypeConfiguration<PaymentAllocationRecord>
{
    public void Configure(EntityTypeBuilder<PaymentAllocationRecord> builder)
    {
        builder.ToTable("payment_allocation", table =>
        {
            table.HasCheckConstraint("ck_payment_allocation_amount", "amount_applied > 0");
            table.HasCheckConstraint("ck_payment_allocation_cash_values",
                "(amount_tendered IS NULL OR amount_tendered >= 0) AND " +
                "(change_amount IS NULL OR change_amount >= 0) AND " +
                "(cash_paid_out IS NULL OR cash_paid_out >= 0) AND " +
                "(card_refunded_amount IS NULL OR card_refunded_amount >= 0)");
            table.HasCheckConstraint("ck_payment_allocation_change_not_over_tendered",
                "amount_tendered IS NULL OR (change_amount IS NOT NULL AND change_amount <= amount_tendered)");
            table.HasCheckConstraint("ck_payment_allocation_metadata", "jsonb_typeof(metadata_json) = 'object'");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.Id, x.PaymentTransactionId, x.PaymentMethodId })
            .HasName("ak_payment_allocation_id_transaction_method");
        builder.HasAlternateKey(x => new { x.Id, x.PaymentMethodId })
            .HasName("ak_payment_allocation_id_method");

        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.PaymentTransactionId).HasColumnName("payment_transaction_id").IsRequired();
        builder.Property(x => x.PaymentMethodId).HasColumnName("payment_method_id").IsRequired();
        builder.Property(x => x.AmountApplied).HasColumnName("amount_applied").HasColumnType("numeric(19,2)").IsRequired();
        builder.Property(x => x.AmountTendered).HasColumnName("amount_tendered").HasColumnType("numeric(19,2)");
        builder.Property(x => x.ChangeAmount).HasColumnName("change_amount").HasColumnType("numeric(19,2)");
        builder.Property(x => x.CashPaidOut).HasColumnName("cash_paid_out").HasColumnType("numeric(19,2)");
        builder.Property(x => x.CardRefundedAmount).HasColumnName("card_refunded_amount").HasColumnType("numeric(19,2)");
        builder.Property(x => x.OriginalPaymentAllocationId).HasColumnName("original_payment_allocation_id");
        builder.Property(x => x.ProviderReference).HasColumnName("provider_reference").HasMaxLength(200);
        builder.Property(x => x.MetadataJson).HasColumnName("metadata_json").HasColumnType("jsonb").HasDefaultValueSql("'{}'::jsonb").IsRequired();

        builder.HasIndex(x => new { x.PaymentTransactionId, x.Id })
            .HasDatabaseName("ix_payment_allocation_transaction");
        builder.HasIndex(x => new { x.PaymentMethodId, x.PaymentTransactionId })
            .HasDatabaseName("ix_payment_allocation_method_transaction");
        builder.HasIndex(x => new { x.OriginalPaymentAllocationId, x.PaymentMethodId })
            .HasFilter("original_payment_allocation_id IS NOT NULL")
            .HasDatabaseName("ix_payment_allocation_original_method");

        builder.HasOne<PaymentTransactionRecord>().WithMany()
            .HasForeignKey(x => x.PaymentTransactionId)
            .HasConstraintName("fk_payment_allocation_transaction")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<PaymentMethodRecord>().WithMany()
            .HasForeignKey(x => x.PaymentMethodId)
            .HasConstraintName("fk_payment_allocation_method")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<PaymentAllocationRecord>().WithMany()
            .HasForeignKey(x => new { x.OriginalPaymentAllocationId, x.PaymentMethodId })
            .HasPrincipalKey(x => new { x.Id, x.PaymentMethodId })
            .HasConstraintName("fk_payment_allocation_original_method")
            .OnDelete(DeleteBehavior.Restrict);
    }
}
