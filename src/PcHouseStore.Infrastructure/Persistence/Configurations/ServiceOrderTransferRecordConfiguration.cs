using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Configurations;

public sealed class ServiceOrderTransferRecordConfiguration
    : IEntityTypeConfiguration<ServiceOrderTransferRecord>
{
    public void Configure(EntityTypeBuilder<ServiceOrderTransferRecord> builder)
    {
        builder.ToTable("service_order_transfer", table =>
        {
            table.HasCheckConstraint(
                "ck_service_order_transfer_status",
                "status IN ('DRAFT', 'IN_TRANSIT', 'REJECTED', 'RETURN_IN_TRANSIT', 'RECEIVED', 'RETURNED_TO_SOURCE', 'CANCELLED')");
            table.HasCheckConstraint(
                "ck_service_order_transfer_distinct_shops",
                "source_shop_id <> destination_shop_id");
            table.HasCheckConstraint(
                "ck_service_order_transfer_version",
                "version > 0");
            table.HasCheckConstraint(
                "ck_service_order_transfer_amounts_non_negative",
                "open_balance_transferred >= 0 AND held_deposit_liability_transferred >= 0");
            table.HasCheckConstraint(
                "ck_service_order_transfer_dispatched_actor_timestamp",
                "(dispatched_by_employee_id IS NULL) = (dispatched_at IS NULL)");
            table.HasCheckConstraint(
                "ck_service_order_transfer_received_actor_timestamp",
                "(received_by_employee_id IS NULL) = (received_at IS NULL)");
            table.HasCheckConstraint(
                "ck_service_order_transfer_rejected_actor_timestamp",
                "(rejected_by_employee_id IS NULL) = (rejected_at IS NULL)");
            table.HasCheckConstraint(
                "ck_service_order_transfer_return_dispatched_actor_timestamp",
                "(return_dispatched_by_employee_id IS NULL) = (return_dispatched_at IS NULL)");
            table.HasCheckConstraint(
                "ck_service_order_transfer_returned_actor_timestamp",
                "(returned_to_source_by_employee_id IS NULL) = (returned_to_source_at IS NULL)");
            table.HasCheckConstraint(
                "ck_service_order_transfer_cancelled_actor_timestamp",
                "(cancelled_by_employee_id IS NULL) = (cancelled_at IS NULL)");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new
        {
            x.Id,
            x.ServiceOrderId,
            x.SourceShopId,
            x.DestinationShopId,
            x.CompanyId
        }).HasName("ak_service_order_transfer_id_order_shops_company");

        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.ServiceOrderId).HasColumnName("service_order_id").IsRequired();
        builder.Property(x => x.SourceShopId).HasColumnName("source_shop_id").IsRequired();
        builder.Property(x => x.DestinationShopId).HasColumnName("destination_shop_id").IsRequired();
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(24).HasDefaultValue("DRAFT").IsRequired();
        builder.Property(x => x.CreatedByEmployeeId).HasColumnName("created_by_employee_id").IsRequired();
        builder.Property(x => x.DispatchedByEmployeeId).HasColumnName("dispatched_by_employee_id");
        builder.Property(x => x.ReceivedByEmployeeId).HasColumnName("received_by_employee_id");
        builder.Property(x => x.RejectedByEmployeeId).HasColumnName("rejected_by_employee_id");
        builder.Property(x => x.ReturnDispatchedByEmployeeId).HasColumnName("return_dispatched_by_employee_id");
        builder.Property(x => x.ReturnedToSourceByEmployeeId).HasColumnName("returned_to_source_by_employee_id");
        builder.Property(x => x.CancelledByEmployeeId).HasColumnName("cancelled_by_employee_id");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.DispatchedAt).HasColumnName("dispatched_at").HasColumnType("timestamp with time zone");
        builder.Property(x => x.ReceivedAt).HasColumnName("received_at").HasColumnType("timestamp with time zone");
        builder.Property(x => x.RejectedAt).HasColumnName("rejected_at").HasColumnType("timestamp with time zone");
        builder.Property(x => x.ReturnDispatchedAt).HasColumnName("return_dispatched_at").HasColumnType("timestamp with time zone");
        builder.Property(x => x.ReturnedToSourceAt).HasColumnName("returned_to_source_at").HasColumnType("timestamp with time zone");
        builder.Property(x => x.CancelledAt).HasColumnName("cancelled_at").HasColumnType("timestamp with time zone");
        builder.Property(x => x.OpenBalanceTransferred).HasColumnName("open_balance_transferred").HasColumnType("numeric(19,2)").HasDefaultValue(0m).IsRequired();
        builder.Property(x => x.HeldDepositLiabilityTransferred).HasColumnName("held_deposit_liability_transferred").HasColumnType("numeric(19,2)").HasDefaultValue(0m).IsRequired();
        builder.Property(x => x.Version).HasColumnName("version").HasColumnType("bigint").HasDefaultValue(1L).IsConcurrencyToken().IsRequired();

        builder.HasOne<ServiceOrderRecord>().WithMany()
            .HasForeignKey(x => new { x.ServiceOrderId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ShopRecord>().WithMany()
            .HasForeignKey(x => new { x.SourceShopId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ShopRecord>().WithMany()
            .HasForeignKey(x => new { x.DestinationShopId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<EmployeeRecord>().WithMany()
            .HasForeignKey(x => new { x.CreatedByEmployeeId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<EmployeeRecord>().WithMany()
            .HasForeignKey(x => new { x.DispatchedByEmployeeId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<EmployeeRecord>().WithMany()
            .HasForeignKey(x => new { x.ReceivedByEmployeeId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<EmployeeRecord>().WithMany()
            .HasForeignKey(x => new { x.RejectedByEmployeeId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<EmployeeRecord>().WithMany()
            .HasForeignKey(x => new { x.ReturnDispatchedByEmployeeId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<EmployeeRecord>().WithMany()
            .HasForeignKey(x => new { x.ReturnedToSourceByEmployeeId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<EmployeeRecord>().WithMany()
            .HasForeignKey(x => new { x.CancelledByEmployeeId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class ServiceOrderTransferFinancialEventRecordConfiguration
    : IEntityTypeConfiguration<ServiceOrderTransferFinancialEventRecord>
{
    public void Configure(EntityTypeBuilder<ServiceOrderTransferFinancialEventRecord> builder)
    {
        builder.ToTable("service_order_transfer_financial_event");

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new
        {
            x.Id,
            x.ServiceOrderTransferId,
            x.ServiceOrderId,
            x.CompanyId
        }).HasName("ak_transfer_financial_event_id_transfer_order_company");
        builder.HasAlternateKey(x => new
        {
            x.Id,
            x.ServiceOrderId,
            x.CompanyId,
            x.CurrencyCode
        }).HasName("ak_transfer_financial_event_id_order_company_currency");

        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.ServiceOrderTransferId).HasColumnName("service_order_transfer_id").IsRequired();
        builder.Property(x => x.ServiceOrderId).HasColumnName("service_order_id").IsRequired();
        builder.Property(x => x.SourceShopId).HasColumnName("source_shop_id").IsRequired();
        builder.Property(x => x.DestinationShopId).HasColumnName("destination_shop_id").IsRequired();
        builder.Property(x => x.EmployeeId).HasColumnName("employee_id").IsRequired();
        builder.Property(x => x.EmployeeNameSnapshot).HasColumnName("employee_name_snapshot").HasColumnType("text").IsRequired();
        builder.Property(x => x.OccurredAt).HasColumnName("occurred_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.CurrencyCode).HasColumnName("currency_code").HasColumnType("character(3)").HasDefaultValue("EUR").IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").IsRequired();

        builder.HasIndex(x => x.ServiceOrderTransferId)
            .IsUnique()
            .HasDatabaseName("uq_transfer_financial_event_transfer");
        builder.HasIndex(x => new
            {
                x.ServiceOrderTransferId,
                x.ServiceOrderId,
                x.SourceShopId,
                x.DestinationShopId,
                x.CompanyId
            })
            .HasDatabaseName("ix_transfer_financial_event_transfer_scope");
        builder.HasIndex(x => new { x.EmployeeId, x.CompanyId })
            .HasDatabaseName("ix_transfer_financial_event_employee_company");

        builder.HasOne<ServiceOrderTransferRecord>().WithMany()
            .HasForeignKey(x => new
            {
                x.ServiceOrderTransferId,
                x.ServiceOrderId,
                x.SourceShopId,
                x.DestinationShopId,
                x.CompanyId
            })
            .HasPrincipalKey(x => new
            {
                x.Id,
                x.ServiceOrderId,
                x.SourceShopId,
                x.DestinationShopId,
                x.CompanyId
            })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<EmployeeRecord>().WithMany()
            .HasForeignKey(x => new { x.EmployeeId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class ServiceOrderTransferEventRecordConfiguration
    : IEntityTypeConfiguration<ServiceOrderTransferEventRecord>
{
    public void Configure(EntityTypeBuilder<ServiceOrderTransferEventRecord> builder)
    {
        builder.ToTable("service_order_transfer_event", table =>
        {
            table.HasCheckConstraint(
                "ck_transfer_event_actor_shop",
                "actor_shop_id IN (source_shop_id, destination_shop_id)");
            table.HasCheckConstraint(
                "ck_transfer_event_financial_reference_shape",
                "(event_type = 'TRANSFER_RECEIVED' AND financial_event_id IS NOT NULL) OR (event_type <> 'TRANSFER_RECEIVED' AND financial_event_id IS NULL)");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.Id, x.ServiceOrderId, x.CompanyId, x.ActorShopId })
            .HasName("ak_transfer_event_id_order_company_actor_shop");

        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.ServiceOrderTransferId).HasColumnName("service_order_transfer_id").IsRequired();
        builder.Property(x => x.ServiceOrderId).HasColumnName("service_order_id").IsRequired();
        builder.Property(x => x.SourceShopId).HasColumnName("source_shop_id").IsRequired();
        builder.Property(x => x.DestinationShopId).HasColumnName("destination_shop_id").IsRequired();
        builder.Property(x => x.ActorShopId).HasColumnName("actor_shop_id").IsRequired();
        builder.Property(x => x.EventType).HasColumnName("event_type").HasMaxLength(48).IsRequired();
        builder.Property(x => x.FromStatus).HasColumnName("from_status").HasMaxLength(24);
        builder.Property(x => x.ToStatus).HasColumnName("to_status").HasMaxLength(24);
        builder.Property(x => x.EmployeeId).HasColumnName("employee_id").IsRequired();
        builder.Property(x => x.EmployeeNameSnapshot).HasColumnName("employee_name_snapshot").HasColumnType("text").IsRequired();
        builder.Property(x => x.Reason).HasColumnName("reason").HasColumnType("text");
        builder.Property(x => x.DeviceCondition).HasColumnName("device_condition").HasColumnType("text");
        builder.Property(x => x.Observations).HasColumnName("observations").HasColumnType("text");
        builder.Property(x => x.FinancialEventId).HasColumnName("financial_event_id");
        builder.Property(x => x.OutcomeReference).HasColumnName("outcome_reference").HasColumnType("text");
        builder.Property(x => x.OccurredAt).HasColumnName("occurred_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.PayloadJson).HasColumnName("payload_json").HasColumnType("jsonb");

        builder.HasIndex(x => new { x.ServiceOrderTransferId })
            .IsUnique()
            .HasFilter("event_type = 'TRANSFER_RECEIVED'")
            .HasDatabaseName("uq_transfer_event_received_per_transfer");
        builder.HasIndex(x => new { x.ServiceOrderId, x.EventType })
            .HasDatabaseName("ix_transfer_event_order_type");
        builder.HasIndex(x => new
            {
                x.ServiceOrderTransferId,
                x.ServiceOrderId,
                x.SourceShopId,
                x.DestinationShopId,
                x.CompanyId
            })
            .HasDatabaseName("ix_transfer_event_transfer_scope");
        builder.HasIndex(x => new { x.ActorShopId, x.CompanyId })
            .HasDatabaseName("ix_transfer_event_actor_shop_company");
        builder.HasIndex(x => new { x.EmployeeId, x.CompanyId })
            .HasDatabaseName("ix_transfer_event_employee_company");
        builder.HasIndex(x => new
            {
                x.FinancialEventId,
                x.ServiceOrderTransferId,
                x.ServiceOrderId,
                x.CompanyId
            })
            .HasFilter("financial_event_id IS NOT NULL")
            .HasDatabaseName("ix_transfer_event_financial_fk");

        builder.HasOne<ServiceOrderTransferRecord>().WithMany()
            .HasForeignKey(x => new
            {
                x.ServiceOrderTransferId,
                x.ServiceOrderId,
                x.SourceShopId,
                x.DestinationShopId,
                x.CompanyId
            })
            .HasPrincipalKey(x => new
            {
                x.Id,
                x.ServiceOrderId,
                x.SourceShopId,
                x.DestinationShopId,
                x.CompanyId
            })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ShopRecord>().WithMany()
            .HasForeignKey(x => new { x.ActorShopId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<EmployeeRecord>().WithMany()
            .HasForeignKey(x => new { x.EmployeeId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ServiceOrderTransferFinancialEventRecord>().WithMany()
            .HasForeignKey(x => new
            {
                x.FinancialEventId,
                x.ServiceOrderTransferId,
                x.ServiceOrderId,
                x.CompanyId
            })
            .HasPrincipalKey(x => new
            {
                x.Id,
                x.ServiceOrderTransferId,
                x.ServiceOrderId,
                x.CompanyId
            })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
