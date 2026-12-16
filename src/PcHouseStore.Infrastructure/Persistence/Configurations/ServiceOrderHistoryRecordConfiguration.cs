using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Configurations;

public sealed class ServiceOrderHistoryRecordConfiguration : IEntityTypeConfiguration<ServiceOrderHistoryRecord>
{
    public void Configure(EntityTypeBuilder<ServiceOrderHistoryRecord> builder)
    {
        builder.ToTable("service_order_history", table =>
        {
            table.HasCheckConstraint(
                "ck_service_order_history_single_source",
                "num_nonnulls(service_order_event_id, payment_transaction_id, deposit_application_id, service_order_transfer_event_id) <= 1");
            table.HasCheckConstraint(
                "ck_service_order_history_not_self_correction",
                "corrects_history_entry_id IS DISTINCT FROM id");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.Id, x.ServiceOrderId, x.CompanyId })
            .HasName("ak_service_order_history_id_order_company");

        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.ServiceOrderId).HasColumnName("service_order_id").IsRequired();
        builder.Property(x => x.ShopId).HasColumnName("shop_id").IsRequired();
        builder.Property(x => x.EmployeeId).HasColumnName("employee_id").IsRequired();
        builder.Property(x => x.EmployeeNameSnapshot).HasColumnName("employee_name_snapshot").HasColumnType("text").IsRequired();
        builder.Property(x => x.EntryType).HasColumnName("entry_type").HasMaxLength(40).IsRequired();
        builder.Property(x => x.Description).HasColumnName("description").HasColumnType("text").IsRequired();
        builder.Property(x => x.MetadataJson).HasColumnName("metadata_json").HasColumnType("jsonb");
        builder.Property(x => x.ServiceOrderEventId).HasColumnName("service_order_event_id");
        builder.Property(x => x.PaymentTransactionId).HasColumnName("payment_transaction_id");
        builder.Property(x => x.DepositApplicationId).HasColumnName("deposit_application_id");
        builder.Property(x => x.ServiceOrderTransferEventId).HasColumnName("service_order_transfer_event_id");
        builder.Property(x => x.CorrectsHistoryEntryId).HasColumnName("corrects_history_entry_id");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").IsRequired();

        builder.HasOne<DepositApplicationRecord>().WithMany()
            .HasForeignKey(x => new
            {
                x.DepositApplicationId,
                x.ServiceOrderId,
                x.CompanyId,
                x.ShopId
            })
            .HasPrincipalKey(x => new
            {
                x.Id,
                x.ServiceOrderId,
                x.CompanyId,
                x.ShopId
            })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ServiceOrderEventRecord>().WithMany()
            .HasForeignKey(x => new
            {
                x.ServiceOrderEventId,
                x.ServiceOrderId,
                x.CompanyId,
                x.ShopId
            })
            .HasPrincipalKey(x => new
            {
                x.Id,
                x.ServiceOrderId,
                x.CompanyId,
                x.ShopId
            })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ServiceOrderTransferEventRecord>().WithMany()
            .HasForeignKey(x => new
            {
                x.ServiceOrderTransferEventId,
                x.ServiceOrderId,
                x.CompanyId,
                x.ShopId
            })
            .HasPrincipalKey(x => new
            {
                x.Id,
                x.ServiceOrderId,
                x.CompanyId,
                x.ActorShopId
            })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ServiceOrderRecord>().WithMany()
            .HasForeignKey(x => new { x.ServiceOrderId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ShopRecord>().WithMany()
            .HasForeignKey(x => new { x.ShopId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<EmployeeRecord>().WithMany()
            .HasForeignKey(x => new { x.EmployeeId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.CompanyId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ServiceOrderHistoryRecord>().WithMany()
            .HasForeignKey(x => new { x.CorrectsHistoryEntryId, x.ServiceOrderId, x.CompanyId })
            .HasPrincipalKey(x => new { x.Id, x.ServiceOrderId, x.CompanyId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => new { x.ServiceOrderId, x.CreatedAt, x.Id })
            .HasFilter("corrects_history_entry_id IS NULL")
            .HasDatabaseName("ix_service_order_history_top_level_chronology");

        builder.HasIndex(x => new { x.CorrectsHistoryEntryId, x.CreatedAt, x.Id })
            .HasFilter("corrects_history_entry_id IS NOT NULL")
            .HasDatabaseName("ix_service_order_history_correction_chronology");

        builder.HasIndex(x => new { x.ServiceOrderId, x.CompanyId })
            .HasDatabaseName("ix_service_order_history_order_company");
        builder.HasIndex(x => new { x.ShopId, x.CompanyId })
            .HasDatabaseName("ix_service_order_history_shop_company");
        builder.HasIndex(x => new { x.EmployeeId, x.CompanyId })
            .HasDatabaseName("ix_service_order_history_employee_company");
        builder.HasIndex(x => new { x.CorrectsHistoryEntryId, x.ServiceOrderId, x.CompanyId })
            .HasFilter("corrects_history_entry_id IS NOT NULL")
            .HasDatabaseName("ix_service_order_history_correction_fk");

        builder.HasIndex(x => new { x.ServiceOrderEventId, x.ServiceOrderId, x.CompanyId, x.ShopId })
            .IsUnique()
            .HasFilter("service_order_event_id IS NOT NULL")
            .HasDatabaseName("uq_service_order_history_event_source");

        builder.HasIndex(x => new { x.PaymentTransactionId, x.ServiceOrderId, x.ShopId, x.CompanyId })
            .IsUnique()
            .HasFilter("payment_transaction_id IS NOT NULL")
            .HasDatabaseName("uq_service_order_history_payment_transaction_source");

        builder.HasIndex(x => new { x.DepositApplicationId, x.ServiceOrderId, x.CompanyId, x.ShopId })
            .IsUnique()
            .HasFilter("deposit_application_id IS NOT NULL")
            .HasDatabaseName("uq_service_order_history_deposit_application_source");

        builder.HasIndex(x => new { x.ServiceOrderTransferEventId, x.ServiceOrderId, x.CompanyId, x.ShopId })
            .IsUnique()
            .HasFilter("service_order_transfer_event_id IS NOT NULL")
            .HasDatabaseName("uq_service_order_history_transfer_event_source");
    }
}
