using PcHouseStore.Application.ServiceOrders.Pickup;
using PcHouseStore.Application.ServiceOrders.Details;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PcHouseStore.Application.ServiceOrders.History;
using PcHouseStore.Application.ServiceOrders.Creation;
using PcHouseStore.Application.ServiceOrders.Edit;
using PcHouseStore.Application.ServiceOrders.Listing;
using PcHouseStore.Application.ServiceOrders.FinancialDetails;
using PcHouseStore.Application.ServiceOrders.StartWork;
using PcHouseStore.Application.ServiceOrders.Diagnosis;
using PcHouseStore.Application.ServiceOrders.MarkNotFixed;
using PcHouseStore.Application.ServiceOrders.MarkFixed;
using PcHouseStore.Application.ServiceOrders.Cancellation;
using PcHouseStore.Application.ServiceOrders.PartsLifecycle;
using PcHouseStore.Application.PartsToBuy;
using PcHouseStore.Application.ServiceOrders.Parts;
using PcHouseStore.Application.Sales.Creation;
using PcHouseStore.Application.Sales.Listing;
using PcHouseStore.Application.Sales.Stock;
using PcHouseStore.Application.Finance.PaymentReceipts;
using PcHouseStore.Application.Stock.Settlement;
using PcHouseStore.Application.Sales.Delivery;
using PcHouseStore.Application.Sales.Cancellation;
using PcHouseStore.Application.Finance.ServiceDeposits;
using PcHouseStore.Application.Finance.CashClosing;
using PcHouseStore.Application.Finance.Refunds;
using PcHouseStore.Application.Stock.Returns;
using PcHouseStore.Application.Stock.Reporting;
using PcHouseStore.Application.Stock.Transfers;
using PcHouseStore.Application.Finance.Reconciliation;
using PcHouseStore.Application.Refurbished.Registration;
using PcHouseStore.Application.Refurbished.Listing;
using PcHouseStore.Application.Refurbished.Details;
using PcHouseStore.Application.Refurbished.Inspections;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Queries;
using PcHouseStore.Infrastructure.Persistence.Repositories;
using PcHouseStore.Infrastructure.Media;
using PcHouseStore.Application.Refurbished.Images;

namespace PcHouseStore.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("PcHouseStore");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("ConnectionStrings:PcHouseStore is required.");

        services.AddSingleton<IRefurbishedUnitImageProcessor, RefurbishedUnitImageProcessor>();
        services.AddDbContext<PcHouseStoreDbContext>(options =>
            options.UseNpgsql(connectionString).UseOpenIddict());
        services.AddDataProtection();
        services.AddSingleton(provider => new ServiceOrderHistoryCursor(
            provider.GetRequiredService<IDataProtectionProvider>()));
        services.AddScoped<ServiceOrderHistoryRepository>();
        services.AddScoped<IServiceOrderHistoryCommitter, ServiceOrderHistoryCommitter>();
        services.AddScoped<PaymentBalanceProjection>();
        services.AddScoped<IServiceOrderHistoryRepository>(provider =>
            provider.GetRequiredService<ServiceOrderHistoryRepository>());
        services.AddScoped<IServiceOrderCreationRepository, ServiceOrderCreationRepository>();
        services.AddScoped<IRefurbishedUnitRegistrationRepository, RefurbishedUnitRegistrationRepository>();
        services.AddScoped<IRefurbishedUnitListRepository, RefurbishedUnitListRepository>();
        services.AddScoped<IRefurbishedUnitDetailsRepository, RefurbishedUnitDetailsRepository>();
        services.AddScoped<IRefurbishedUnitInspectionRepository, RefurbishedUnitInspectionRepository>();
        services.AddScoped<IRefurbishedUnitImageUploadRepository, RefurbishedUnitImageUploadRepository>();
        services.AddScoped<IRefurbishedUnitImageQueryRepository, RefurbishedUnitImageQueryRepository>();
        services.AddScoped<IServiceOrderEditRepository, ServiceOrderEditRepository>();
        services.AddScoped<ISaleCreationRepository, SaleCreationRepository>();
        services.AddScoped<IPaymentReceiptRepository, PaymentReceiptRepository>();
        services.AddScoped<IServiceDepositRepository, ServiceDepositRepository>();
        services.AddScoped<ICashClosingRepository, CashClosingRepository>();
        services.AddScoped<IPaymentRefundRepository, PaymentRefundRepository>();
        services.AddScoped<IFinancialReconciliationRepository, FinancialReconciliationRepository>();
        services.AddScoped<IServiceOrderSettlementStockConsumer, ServiceOrderSettlementStockConsumer>();
        services.AddScoped<ISaleSettlementStockConsumer, SaleSettlementStockConsumer>();
        services.AddScoped<ISaleListRepository, SaleListRepository>();
        services.AddScoped<ISaleStockReservationRepository, SaleStockReservationRepository>();
        services.AddScoped<ISaleDeliveryRepository, SaleDeliveryRepository>();
        services.AddScoped<ISaleCancellationRepository, SaleCancellationRepository>();
        services.AddScoped<IStockReturnInspectionRepository, StockReturnInspectionRepository>();
        services.AddScoped<IStockReturnCreationRepository, StockReturnCreationRepository>();
        services.AddScoped<IStockReturnDetailsRepository, StockReturnDetailsRepository>();
        services.AddScoped<IStockInventoryBalancesRepository, StockInventoryBalancesRepository>();
        services.AddScoped<IStockReservationsRepository, StockReservationsRepository>();
        services.AddScoped<IStockMovementHistoryRepository, StockMovementHistoryRepository>();
        services.AddScoped<IStockTransferListRepository, StockTransferListRepository>();
        services.AddScoped<IStockTransferCreationRepository, StockTransferCreationRepository>();
        services.AddScoped<IStockTransferDispatchRepository, StockTransferDispatchRepository>();
        services.AddScoped<IStockTransferReceiptRepository, StockTransferReceiptRepository>();
        services.AddScoped<IStockTransferDiscrepancyRepository, StockTransferDiscrepancyRepository>();
        services.AddScoped<IStockTransferUnitDiscrepancyRepository, StockTransferUnitDiscrepancyRepository>();
        services.AddScoped<IStockTransferDiscrepancyResolutionRepository, StockTransferDiscrepancyResolutionRepository>();
        services.AddScoped<ISaleCancellationStockConsumer, SaleCancellationStockConsumer>();
        services.AddScoped<IServiceOrderStartWorkRepository, ServiceOrderStartWorkRepository>();
        services.AddScoped<IServiceOrderDiagnosisRepository, ServiceOrderDiagnosisRepository>();
        services.AddScoped<IServiceOrderMarkNotFixedRepository, ServiceOrderMarkNotFixedRepository>();
        services.AddScoped<IServiceOrderMarkFixedRepository, ServiceOrderMarkFixedRepository>();
        services.AddScoped<IServiceOrderCancellationRepository, ServiceOrderCancellationRepository>();
        services.AddScoped<IServiceOrderPartsLifecycleRepository, ServiceOrderPartsLifecycleRepository>();
        services.AddScoped<IServiceOrderPickupRepository, ServiceOrderPickupRepository>();
        services.AddScoped<IServiceOrderPickupPreviewRepository>(provider =>
            provider.GetRequiredService<IServiceOrderPickupRepository>() as IServiceOrderPickupPreviewRepository
            ?? throw new InvalidOperationException("The pickup repository does not implement its preview contract."));
        services.AddScoped<IServiceOrderListRepository, ServiceOrderListRepository>();
        services.AddScoped<IServiceOrderDetailRepository, ServiceOrderDetailRepository>();
        services.AddScoped<IServiceOrderFinancialDetailsRepository, ServiceOrderFinancialDetailsRepository>();
        services.AddScoped<IPartsToBuyRepository, PartsToBuyRepository>();
        services.AddScoped<IManualPartsToBuyEntryRepository, ManualPartsToBuyEntryRepository>();
        services.AddScoped<IServicePartRequirementRepository, ServicePartRequirementRepository>();
        services.AddScoped<IServicePartRequirementDetailsRepository, ServicePartRequirementDetailsRepository>();
        return services;
    }
}
