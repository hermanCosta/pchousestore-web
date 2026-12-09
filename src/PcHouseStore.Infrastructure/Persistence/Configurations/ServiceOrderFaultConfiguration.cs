using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Configurations;

public sealed class ServiceOrderFaultRecordConfiguration : IEntityTypeConfiguration<ServiceOrderFaultRecord>
{
    public void Configure(EntityTypeBuilder<ServiceOrderFaultRecord> builder)
    {
        builder.ToTable("service_order_fault");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.ServiceOrderId).HasColumnName("service_order_id").IsRequired();
        builder.Property(x => x.FaultId).HasColumnName("fault_id").IsRequired();
        builder.Property(x => x.DescriptionSnapshot).HasColumnName("description_snapshot").HasColumnType("text").IsRequired();
        builder.Property(x => x.RemovedAt).HasColumnName("removed_at").HasColumnType("timestamp with time zone");
        builder.HasIndex(x => new { x.ServiceOrderId, x.FaultId }).IsUnique().HasDatabaseName("uq_service_order_fault_order_fault");
        builder.HasOne<ServiceOrderRecord>().WithMany()
            .HasForeignKey(x => x.ServiceOrderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FaultRecord>().WithMany()
            .HasForeignKey(x => x.FaultId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class IdempotencyRecordConfiguration : IEntityTypeConfiguration<IdempotencyRecord>
{
    public void Configure(EntityTypeBuilder<IdempotencyRecord> builder)
    {
        builder.ToTable("idempotency_record", table =>
        {
            table.HasCheckConstraint(
                "ck_idempotency_record_completion_shape",
                "(completed_at IS NULL AND expires_at IS NULL AND response_status IS NULL AND response_body IS NULL AND response_location IS NULL) OR (completed_at IS NOT NULL AND expires_at IS NOT NULL AND response_status IS NOT NULL AND response_body IS NOT NULL)");
            table.HasCheckConstraint("ck_idempotency_record_request_hash", "request_hash ~ '^[0-9a-f]{64}$'");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.ShopId).HasColumnName("shop_id").IsRequired();
        builder.Property(x => x.OperationCode).HasColumnName("operation_code").HasMaxLength(80).IsRequired();
        builder.Property(x => x.ResourceType).HasColumnName("resource_type").HasMaxLength(40).IsRequired();
        builder.Property(x => x.ResourceId).HasColumnName("resource_id").IsRequired();
        builder.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key").IsRequired();
        builder.Property(x => x.RequestHash).HasColumnName("request_hash").HasColumnType("character(64)").IsRequired();
        builder.Property(x => x.ResponseStatus).HasColumnName("response_status");
        builder.Property(x => x.ResponseBody).HasColumnName("response_body").HasColumnType("jsonb");
        builder.Property(x => x.ResponseLocation).HasColumnName("response_location").HasColumnType("text");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.CompletedAt).HasColumnName("completed_at").HasColumnType("timestamp with time zone");
        builder.Property(x => x.ExpiresAt).HasColumnName("expires_at").HasColumnType("timestamp with time zone");
        builder.HasIndex(x => new { x.ShopId, x.OperationCode, x.ResourceType, x.ResourceId, x.IdempotencyKey })
            .IsUnique().HasDatabaseName("uq_idempotency_record_scope_key");
        builder.HasIndex(x => x.ExpiresAt).HasFilter("expires_at IS NOT NULL").HasDatabaseName("ix_idempotency_record_expires_at");
        builder.HasOne<ShopRecord>().WithMany().HasForeignKey(x => x.ShopId).OnDelete(DeleteBehavior.Restrict);
    }
}
