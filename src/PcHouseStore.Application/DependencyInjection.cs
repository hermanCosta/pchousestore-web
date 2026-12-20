using PcHouseStore.Application.ServiceOrders.Pickup;
using PcHouseStore.Application.ServiceOrders.Details;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PcHouseStore.Application.ServiceOrders.History;
using PcHouseStore.Application.ServiceOrders.Creation;
using PcHouseStore.Application.ServiceOrders.Listing;
using PcHouseStore.Application.ServiceOrders.FinancialDetails;
using PcHouseStore.Application.ServiceOrders.StartWork;
using PcHouseStore.Application.ServiceOrders.Diagnosis;
using PcHouseStore.Application.ServiceOrders.MarkNotFixed;
using PcHouseStore.Application.ServiceOrders.PartsLifecycle;
using PcHouseStore.Application.PartsToBuy;
using PcHouseStore.Application.ServiceOrders.Parts;
using PcHouseStore.Application.Sales.Creation;
using PcHouseStore.Application.Sales.Listing;
using PcHouseStore.Application.Sales.Stock;
using PcHouseStore.Application.Finance.PaymentReceipts;
using PcHouseStore.Application.Sales.Delivery;
using PcHouseStore.Application.Sales.Cancellation;
using PcHouseStore.Application.Finance.ServiceDeposits;
using PcHouseStore.Application.Finance.CashClosing;
using PcHouseStore.Application.Finance.Refunds;
using PcHouseStore.Application.Stock.Returns;
using PcHouseStore.Application.Stock.Transfers;
using PcHouseStore.Application.Finance.Reconciliation;

namespace PcHouseStore.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.TryAddSingleton<TimeProvider>(TimeProvider.System);
        services.TryAddSingleton<IServiceOrderHistoryQueryValidator, ServiceOrderHistoryQueryValidator>();
        services.TryAddSingleton<IServiceOrderHistoryNoteValidator, ServiceOrderHistoryNoteValidator>();
        services.TryAddScoped<IServiceOrderHistoryQueryHandler, ServiceOrderHistoryQueryHandler>();
        services.TryAddScoped<IServiceOrderDetailQueryHandler, ServiceOrderDetailQueryHandler>();
        services.TryAddScoped<IServiceOrderHistoryNoteCommandHandler, ServiceOrderHistoryNoteCommandHandler>();
        services.TryAddSingleton<IServiceOrderCreationValidator, ServiceOrderCreationValidator>();
        services.TryAddScoped<IServiceOrderCreationCommandHandler, ServiceOrderCreationCommandHandler>();
        services.TryAddSingleton<ISaleCreationValidator, SaleCreationValidator>();
        services.TryAddScoped<ISaleCreationCommandHandler, SaleCreationCommandHandler>();
        services.TryAddSingleton<PaymentReceiptValidator>();
        services.TryAddScoped<IPaymentReceiptCommandHandler, PaymentReceiptCommandHandler>();
        services.TryAddSingleton<ServiceDepositValidator>();
        services.TryAddScoped<IServiceDepositCommandHandler, ServiceDepositCommandHandler>();
        services.TryAddSingleton<CashClosingValidator>();
        services.TryAddScoped<ICashClosingCommandHandler, CashClosingCommandHandler>();
        services.TryAddSingleton<PaymentRefundValidator>();
        services.TryAddScoped<IPaymentRefundCommandHandler, PaymentRefundCommandHandler>();
        services.TryAddScoped<IFinancialReconciliationCommandHandler, FinancialReconciliationCommandHandler>();
        services.TryAddSingleton<ISaleListQueryValidator, SaleListQueryValidator>();
        services.TryAddScoped<ISaleListQueryHandler, SaleListQueryHandler>();
        services.TryAddScoped<ISaleDetailsQueryHandler, SaleDetailsQueryHandler>();
        services.TryAddScoped<ISaleStockReservationCommandHandler, SaleStockReservationCommandHandler>();
        services.TryAddSingleton<SaleDeliveryValidator>();
        services.TryAddScoped<ISaleDeliveryCommandHandler, SaleDeliveryCommandHandler>();
        services.TryAddSingleton<SaleCancellationValidator>();
        services.TryAddScoped<ISaleCancellationCommandHandler, SaleCancellationCommandHandler>();
        services.TryAddSingleton<StockReturnInspectionValidator>();
        services.TryAddSingleton<StockReturnCreationValidator>();
        services.TryAddScoped<IStockReturnInspectionCommandHandler, StockReturnInspectionCommandHandler>();
        services.TryAddScoped<IStockReturnCreationCommandHandler, StockReturnCreationCommandHandler>();
        services.TryAddSingleton<StockTransferListQueryValidator>();
        services.TryAddScoped<IStockTransferListQueryHandler, StockTransferListQueryHandler>();
        services.TryAddSingleton<StockTransferCreationValidator>();
        services.TryAddScoped<IStockTransferCreationCommandHandler, StockTransferCreationCommandHandler>();
        services.TryAddSingleton<StockTransferDispatchValidator>();
        services.TryAddScoped<IStockTransferDispatchCommandHandler, StockTransferDispatchCommandHandler>();
        services.TryAddSingleton<StockTransferReceiptValidator>();
        services.TryAddScoped<IStockTransferReceiptCommandHandler, StockTransferReceiptCommandHandler>();
        services.TryAddScoped<IServiceOrderStartWorkCommandHandler, ServiceOrderStartWorkCommandHandler>();
        services.TryAddScoped<IServiceOrderDiagnosisCommandHandler, ServiceOrderDiagnosisCommandHandler>();
        services.TryAddScoped<IServiceOrderMarkNotFixedCommandHandler, MarkServiceOrderNotFixedCommandHandler>();
        services.TryAddScoped<IServiceOrderPartsLifecycleCommandHandler, ServiceOrderPartsLifecycleCommandHandler>();
        services.TryAddScoped<IServiceOrderPickupCommandHandler, ServiceOrderPickupCommandHandler>();
        services.TryAddScoped<IServiceOrderPickupPreviewQueryHandler, ServiceOrderPickupPreviewQueryHandler>();
        services.TryAddSingleton<IServiceOrderListQueryValidator, ServiceOrderListQueryValidator>();
        services.TryAddScoped<IPartsToBuyQueryHandler, PartsToBuyQueryHandler>();
        services.TryAddScoped<IManualPartsToBuyEntryCommandHandler, ManualPartsToBuyEntryCommandHandler>();
        services.TryAddScoped<IServicePartRequirementCommandHandler, ServicePartRequirementCommandHandler>();
        services.TryAddScoped<IServicePartRequirementDetailsQueryHandler, ServicePartRequirementDetailsQueryHandler>();
        services.TryAddScoped<IServiceOrderListQueryHandler, ServiceOrderListQueryHandler>();
        services.TryAddScoped<IServiceOrderFinancialDetailsQueryHandler, ServiceOrderFinancialDetailsQueryHandler>();
        return services;
    }
}
