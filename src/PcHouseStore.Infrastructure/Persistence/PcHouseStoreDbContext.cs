using Microsoft.EntityFrameworkCore;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence;

public sealed class PcHouseStoreDbContext(DbContextOptions<PcHouseStoreDbContext> options)
    : DbContext(options)
{
    public DbSet<CompanyRecord> Companies => Set<CompanyRecord>();
    public DbSet<ShopRecord> Shops => Set<ShopRecord>();
    public DbSet<PersonRecord> People => Set<PersonRecord>();
    public DbSet<CustomerRecord> Customers => Set<CustomerRecord>();
    public DbSet<DeviceRecord> Devices => Set<DeviceRecord>();
    public DbSet<RefurbishedConditionGradeRecord> RefurbishedConditionGrades => Set<RefurbishedConditionGradeRecord>();
    public DbSet<RefurbishedUnitAssetCodeCounterRecord> RefurbishedUnitAssetCodeCounters => Set<RefurbishedUnitAssetCodeCounterRecord>();
    public DbSet<RefurbishedUnitRecord> RefurbishedUnits => Set<RefurbishedUnitRecord>();
    public DbSet<ProductAttributeDefinitionRecord> ProductAttributeDefinitions => Set<ProductAttributeDefinitionRecord>();
    public DbSet<RefurbishedUnitAttributeValueRecord> RefurbishedUnitAttributeValues => Set<RefurbishedUnitAttributeValueRecord>();
    public DbSet<RefurbishedUnitAccessoryRecord> RefurbishedUnitAccessories => Set<RefurbishedUnitAccessoryRecord>();
    public DbSet<RefurbishedUnitEventRecord> RefurbishedUnitEvents => Set<RefurbishedUnitEventRecord>();
    public DbSet<RefurbishedUnitAcquisitionCostHistoryRecord> RefurbishedUnitAcquisitionCostHistory => Set<RefurbishedUnitAcquisitionCostHistoryRecord>();
    public DbSet<RefurbishedUnitSalePriceHistoryRecord> RefurbishedUnitSalePriceHistory => Set<RefurbishedUnitSalePriceHistoryRecord>();
    public DbSet<RefurbishedInspectionChecklistRecord> RefurbishedInspectionChecklists => Set<RefurbishedInspectionChecklistRecord>();
    public DbSet<RefurbishedUnitInspectionRecord> RefurbishedUnitInspections => Set<RefurbishedUnitInspectionRecord>();
    public DbSet<StoredImageRecord> StoredImages => Set<StoredImageRecord>();
    public DbSet<RefurbishedUnitImageRecord> RefurbishedUnitImages => Set<RefurbishedUnitImageRecord>();
    public DbSet<ServiceOrderRecord> ServiceOrders => Set<ServiceOrderRecord>();
    public DbSet<ServiceOrderItemRecord> ServiceOrderItems => Set<ServiceOrderItemRecord>();
    public DbSet<ServiceOrderFaultRecord> ServiceOrderFaults => Set<ServiceOrderFaultRecord>();
    public DbSet<ServiceOrderHistoryRecord> ServiceOrderHistory => Set<ServiceOrderHistoryRecord>();
    public DbSet<ServiceOrderEventRecord> ServiceOrderEvents => Set<ServiceOrderEventRecord>();
    public DbSet<ServiceDepositRecord> ServiceDeposits => Set<ServiceDepositRecord>();
    public DbSet<DepositApplicationRecord> DepositApplications => Set<DepositApplicationRecord>();
    public DbSet<DailyClosingRecord> DailyClosings => Set<DailyClosingRecord>();
    public DbSet<DailyClosingCashCountRecord> DailyClosingCashCounts => Set<DailyClosingCashCountRecord>();
    public DbSet<CashMovementRecord> CashMovements => Set<CashMovementRecord>();
    public DbSet<DailyClosingCorrectionRecord> DailyClosingCorrections => Set<DailyClosingCorrectionRecord>();
    public DbSet<FinancialReconciliationRunRecord> FinancialReconciliationRuns => Set<FinancialReconciliationRunRecord>();
    public DbSet<FinancialReconciliationFindingRecord> FinancialReconciliationFindings => Set<FinancialReconciliationFindingRecord>();
    public DbSet<ServiceDepositEventRecord> ServiceDepositEvents => Set<ServiceDepositEventRecord>();
    public DbSet<PaymentMethodRecord> PaymentMethods => Set<PaymentMethodRecord>();
    public DbSet<ShopPaymentMethodRecord> ShopPaymentMethods => Set<ShopPaymentMethodRecord>();
    public DbSet<PaymentTransactionRecord> PaymentTransactions => Set<PaymentTransactionRecord>();
    public DbSet<PaymentAllocationRecord> PaymentAllocations => Set<PaymentAllocationRecord>();
    public DbSet<SaleRecord> Sales => Set<SaleRecord>();
    public DbSet<SaleItemRecord> SaleItems => Set<SaleItemRecord>();
    public DbSet<SaleEventRecord> SaleEvents => Set<SaleEventRecord>();
    public DbSet<ServiceOrderTransferRecord> ServiceOrderTransfers => Set<ServiceOrderTransferRecord>();
    public DbSet<ServiceOrderTransferEventRecord> ServiceOrderTransferEvents => Set<ServiceOrderTransferEventRecord>();
    public DbSet<ServiceOrderTransferFinancialEventRecord> ServiceOrderTransferFinancialEvents => Set<ServiceOrderTransferFinancialEventRecord>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();
    public DbSet<ProductCategoryRecord> ProductCategories => Set<ProductCategoryRecord>();
    public DbSet<CatalogItemRecord> CatalogItems => Set<CatalogItemRecord>();
    public DbSet<ShopInventoryRecord> ShopInventories => Set<ShopInventoryRecord>();
    public DbSet<InventoryMovementRecord> InventoryMovements => Set<InventoryMovementRecord>();
    public DbSet<StockReturnRecord> StockReturns => Set<StockReturnRecord>();
    public DbSet<StockReturnLineRecord> StockReturnLines => Set<StockReturnLineRecord>();
    public DbSet<InventoryReservationRecord> InventoryReservations => Set<InventoryReservationRecord>();
    public DbSet<InventoryReservationLineRecord> InventoryReservationLines => Set<InventoryReservationLineRecord>();
    public DbSet<ServicePartRequirementRecord> ServicePartRequirements => Set<ServicePartRequirementRecord>();
    public DbSet<ManualPartsToBuyEntryRecord> ManualPartsToBuyEntries => Set<ManualPartsToBuyEntryRecord>();
    public DbSet<ProductExternalReferenceRecord> ProductExternalReferences => Set<ProductExternalReferenceRecord>();
    public DbSet<ManualPartsToBuyReferenceRecord> ManualPartsToBuyReferences => Set<ManualPartsToBuyReferenceRecord>();
    public DbSet<FaultRecord> Faults => Set<FaultRecord>();
    public DbSet<CatalogueAuditEventRecord> CatalogueAuditEvents => Set<CatalogueAuditEventRecord>();
    public DbSet<EmployeeRecord> Employees => Set<EmployeeRecord>();
    public DbSet<EmployeeRoleAssignmentRecord> EmployeeRoleAssignments => Set<EmployeeRoleAssignmentRecord>();
    public DbSet<ShopAccessCredentialRecord> ShopAccessCredentials => Set<ShopAccessCredentialRecord>();
    public DbSet<ShopAccessCredentialEventRecord> ShopAccessCredentialEvents => Set<ShopAccessCredentialEventRecord>();
    public DbSet<ShopSessionRecord> ShopSessions => Set<ShopSessionRecord>();
    public DbSet<SystemServiceSigningKeyRecord> SystemServices => Set<SystemServiceSigningKeyRecord>();
    public DbSet<SystemServiceKeyEventRecord> SystemServiceKeyEvents => Set<SystemServiceKeyEventRecord>();

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        EnsureAuditRecordsAreAppendOnly();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        EnsureAuditRecordsAreAppendOnly();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void EnsureAuditRecordsAreAppendOnly()
    {
        var historyChanged = ChangeTracker.Entries<ServiceOrderHistoryRecord>()
            .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted);
        var eventChanged = ChangeTracker.Entries<ServiceOrderEventRecord>()
            .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted);
        var depositApplicationChanged = ChangeTracker.Entries<DepositApplicationRecord>()
            .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted);
        var depositEventChanged = ChangeTracker.Entries<ServiceDepositEventRecord>()
            .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted);
        var transferEventChanged = ChangeTracker.Entries<ServiceOrderTransferEventRecord>()
            .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted);
        var transferFinancialEventChanged = ChangeTracker.Entries<ServiceOrderTransferFinancialEventRecord>()
            .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted);
        var saleEventChanged = ChangeTracker.Entries<SaleEventRecord>()
            .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted);
        var dailyClosingDeleted = ChangeTracker.Entries<DailyClosingRecord>()
            .Any(entry => entry.State == EntityState.Deleted);
        var dailyClosingInvalidUpdate = ChangeTracker.Entries<DailyClosingRecord>()
            .Where(entry => entry.State == EntityState.Modified)
            .Any(entry =>
                entry.OriginalValues.GetValue<string>(nameof(DailyClosingRecord.Status)) != "OPEN" ||
                entry.CurrentValues.GetValue<string>(nameof(DailyClosingRecord.Status)) != "CLOSED" ||
                entry.Property(nameof(DailyClosingRecord.CompanyId)).IsModified ||
                entry.Property(nameof(DailyClosingRecord.ShopId)).IsModified ||
                entry.Property(nameof(DailyClosingRecord.BusinessDate)).IsModified ||
                entry.Property(nameof(DailyClosingRecord.CurrencyCode)).IsModified ||
                entry.Property(nameof(DailyClosingRecord.OpeningFloat)).IsModified ||
                entry.Property(nameof(DailyClosingRecord.OpenedByEmployeeId)).IsModified ||
                entry.Property(nameof(DailyClosingRecord.OpenedAt)).IsModified);
        var cashCountChanged = ChangeTracker.Entries<DailyClosingCashCountRecord>()
            .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted);
        var cashMovementChanged = ChangeTracker.Entries<CashMovementRecord>()
            .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted);
        var closingCorrectionChanged = ChangeTracker.Entries<DailyClosingCorrectionRecord>()
            .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted);
        var inventoryMovementChanged = ChangeTracker.Entries<InventoryMovementRecord>()
            .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted);
        var refurbishedUnitEventChanged = ChangeTracker.Entries<RefurbishedUnitEventRecord>()
            .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted);
        var refurbishedAcquisitionCostHistoryChanged = ChangeTracker.Entries<RefurbishedUnitAcquisitionCostHistoryRecord>()
            .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted);
        var refurbishedSalePriceHistoryChanged = ChangeTracker.Entries<RefurbishedUnitSalePriceHistoryRecord>()
            .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted);
        var refurbishedInspectionChanged = ChangeTracker.Entries<RefurbishedUnitInspectionRecord>()
            .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted);
        var refurbishedUnitDeleted = ChangeTracker.Entries<RefurbishedUnitRecord>()
            .Any(entry => entry.State == EntityState.Deleted);
        var storedImageChanged = ChangeTracker.Entries<StoredImageRecord>()
            .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted);
        var refurbishedUnitImageChanged = ChangeTracker.Entries<RefurbishedUnitImageRecord>()
            .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted);

        if (historyChanged || eventChanged || depositApplicationChanged || depositEventChanged || transferEventChanged || transferFinancialEventChanged || inventoryMovementChanged || saleEventChanged || refurbishedUnitEventChanged || refurbishedAcquisitionCostHistoryChanged || refurbishedSalePriceHistoryChanged || refurbishedInspectionChanged || refurbishedUnitDeleted || storedImageChanged || refurbishedUnitImageChanged || dailyClosingDeleted || dailyClosingInvalidUpdate || cashCountChanged || cashMovementChanged || closingCorrectionChanged)
        {
            throw new InvalidOperationException(
                "ServiceOrderHistory, ServiceOrderEvent, DepositApplication, ServiceDepositEvent, transfer audit/financial event InventoryMovement, SaleEvent, RefurbishedUnitEvent, RefurbishedUnitAcquisitionCostHistory, RefurbishedUnitSalePriceHistory, RefurbishedUnitInspection and RefurbishedUnit cannot be physically deleted, StoredImage and RefurbishedUnitImage evidence are immutable, DailyClosingCashCount, CashMovement and DailyClosingCorrection records are append-only. DailyClosing may transition only once from OPEN to CLOSED.");
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PcHouseStoreDbContext).Assembly);
        modelBuilder.UseOpenIddict();
        base.OnModelCreating(modelBuilder);
    }
}
