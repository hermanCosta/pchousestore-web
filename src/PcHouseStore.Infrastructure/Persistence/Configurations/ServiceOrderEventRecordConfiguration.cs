using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Configurations;

public sealed class ServiceOrderEventRecordConfiguration : IEntityTypeConfiguration<ServiceOrderEventRecord>
{
    public void Configure(EntityTypeBuilder<ServiceOrderEventRecord> builder)
    {
        builder.ToTable("service_order_event");

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.Id, x.ServiceOrderId, x.CompanyId, x.ShopId })
            .HasName("ak_service_order_event_id_order_company_shop");

        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(x => x.CompanyId).HasColumnName("company_id").IsRequired();
        builder.Property(x => x.ServiceOrderId).HasColumnName("service_order_id").IsRequired();
        builder.Property(x => x.ShopId).HasColumnName("shop_id").IsRequired();
        builder.Property(x => x.EmployeeId).HasColumnName("employee_id").IsRequired();
        builder.Property(x => x.EventType).HasColumnName("event_type").HasMaxLength(64).IsRequired();
        builder.Property(x => x.FromStatus).HasColumnName("from_status").HasMaxLength(24);
        builder.Property(x => x.ToStatus).HasColumnName("to_status").HasMaxLength(24);
        builder.Property(x => x.Description).HasColumnName("description").HasColumnType("text").IsRequired();
        builder.Property(x => x.PayloadJson).HasColumnName("payload_json").HasColumnType("jsonb");
        builder.Property(x => x.OccurredAt).HasColumnName("occurred_at")
            .HasColumnType("timestamp with time zone").IsRequired();

        builder.HasIndex(x => new { x.ServiceOrderId, x.CompanyId })
            .HasDatabaseName("ix_service_order_event_order_company");
        builder.HasIndex(x => new { x.ShopId, x.CompanyId })
            .HasDatabaseName("ix_service_order_event_shop_company");
        builder.HasIndex(x => new { x.EmployeeId, x.CompanyId })
            .HasDatabaseName("ix_service_order_event_employee_company");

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
    }
}
