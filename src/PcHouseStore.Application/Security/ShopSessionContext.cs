namespace PcHouseStore.Application.Security;

public interface IShopSessionContext
{
    long CompanyId { get; }
    long ShopId { get; }
}

public sealed record EmployeeCredentialChallenge(string EmployeeCode, string Password);
public sealed record ValidatedEmployee(long EmployeeId, string EmployeeNameSnapshot, string Profile);
public sealed class EmployeeCredentialChallengeException(string code, string message, int statusCode)
    : Exception(message)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
}

public enum EmployeeProtectedOperation
{
    ServiceOrderHistoryNote, ServiceOrderCreate, ServiceOrderEdit, ServiceOrderStartWork,
    ServiceOrderDiagnosis, ServiceOrderMarkNotFixed, ServiceOrderMarkFixed, ServiceOrderCancel,
    ServiceOrderAwaitingParts, ServiceOrderResume, ServiceOrderPartStock, ServiceOrderPickup,
    PartsToBuyManualEntry, SaleCreate, SaleStock, ServiceOrderPayment, SalePayment, SaleDelivery,
    SaleCancellation, ServiceDepositCreate, ServiceDepositReceipt, ServiceDepositApply,
    ServiceDepositForfeit, DailyCashOpen, DailyCashMovement, DailyCashClose, DailyCashCorrection,
    PaymentRefundCreate, PaymentRefundSettle, PaymentRefundVoid, FinancialReconciliationRun,
    StockTransferCreate, StockTransferDispatch, StockTransferReceive,
    StockTransferDiscrepancyRegister, StockTransferDiscrepancyResolve, RefurbishedUnitRegister, RefurbishedUnitInspect, RefurbishedUnitImageUpload, RefurbishedUnitImageView
}

public static class ServiceOrderHistoryNotePermission
{
    public static bool IsAllowedProfile(string? profile) => profile?.Trim().ToUpperInvariant() is "EMPLOYEE" or "MANAGER" or "ADMIN";
}
public static class ServiceOrderCreatePermission
{
    public static bool IsAllowedProfile(string? profile) => profile?.Trim().ToUpperInvariant() is "EMPLOYEE" or "MANAGER" or "ADMIN";
}
public static class ServiceOrderStartWorkPermission
{
    public static bool IsAllowedProfile(string? profile) => profile?.Trim().ToUpperInvariant() is "EMPLOYEE" or "MANAGER" or "ADMIN";
}
public interface IEmployeeCredentialChallengeValidator
{
    Task<ValidatedEmployee> ValidateAsync(EmployeeCredentialChallenge challenge, long companyId, EmployeeProtectedOperation operation, CancellationToken cancellationToken = default);
}
public static class ServiceOrderPartStockPermission
{
    public static bool IsAllowedProfile(string? profile) => profile?.Trim().ToUpperInvariant() is "EMPLOYEE" or "MANAGER" or "ADMIN";
}
public static class PartsToBuyManualEntryPermission
{
    public static bool IsAllowedProfile(string? profile) => profile?.Trim().ToUpperInvariant() is "EMPLOYEE" or "MANAGER" or "ADMIN";
}
public static class ServiceOrderDiagnosisPermission
{
    public static bool IsAllowedProfile(string? profile) => profile?.Trim().ToUpperInvariant() is "EMPLOYEE" or "MANAGER" or "ADMIN";
}
public static class SaleCreatePermission
{
    public static bool IsAllowedProfile(string? profile) => profile?.Trim().ToUpperInvariant() is "EMPLOYEE" or "MANAGER" or "ADMIN";
}
public static class SaleStockPermission
{
    public static bool IsAllowedProfile(string? profile) => profile?.Trim().ToUpperInvariant() is "EMPLOYEE" or "MANAGER" or "ADMIN";
}
public static class ServiceOrderPaymentPermission
{
    public static bool IsAllowedProfile(string? profile) => profile?.Trim().ToUpperInvariant() is "EMPLOYEE" or "MANAGER" or "ADMIN";
}
public static class SalePaymentPermission
{
    public static bool IsAllowedProfile(string? profile) => profile?.Trim().ToUpperInvariant() is "EMPLOYEE" or "MANAGER" or "ADMIN";
}
public static class SaleDeliveryPermission
{
    public static bool IsAllowedProfile(string? profile) => profile?.Trim().ToUpperInvariant() is "EMPLOYEE" or "MANAGER" or "ADMIN";
}
public static class SaleCancellationPermission
{
    public static bool IsAllowedProfile(string? profile) => profile?.Trim().ToUpperInvariant() is "EMPLOYEE" or "MANAGER" or "ADMIN";
}
public static class ServiceDepositCreatePermission
{
    public static bool IsAllowedProfile(string? profile) => profile?.Trim().ToUpperInvariant() is "EMPLOYEE" or "MANAGER" or "ADMIN";
}
public static class ServiceDepositReceiptPermission
{
    public static bool IsAllowedProfile(string? profile) => profile?.Trim().ToUpperInvariant() is "EMPLOYEE" or "MANAGER" or "ADMIN";
}
public static class ServiceDepositApplyPermission
{
    public static bool IsAllowedProfile(string? profile) => profile?.Trim().ToUpperInvariant() is "EMPLOYEE" or "MANAGER" or "ADMIN";
}
public static class ServiceDepositForfeitPermission
{
    public static bool IsAllowedProfile(string? profile) => profile?.Trim().ToUpperInvariant() is "MANAGER";
}
public static class DailyCashPermission
{
    public static bool IsAllowedProfile(string? profile) => profile?.Trim().ToUpperInvariant() is "MANAGER" or "ADMIN";
}
public static class CashMovementPermission
{
    public static bool IsAllowedProfile(string? profile) => profile?.Trim().ToUpperInvariant() is "EMPLOYEE" or "MANAGER" or "ADMIN";
}
public static class FinancialReconciliationPermission
{
    public static bool IsAllowedProfile(string? profile) => profile?.Trim().ToUpperInvariant() is "MANAGER" or "ADMIN";
}
public static class PaymentRefundPermission
{
    public static bool IsAllowedProfile(string? profile) => profile?.Trim().ToUpperInvariant() is "MANAGER" or "ADMIN";
}

public static class RefurbishedUnitInspectPermission
{
    public static bool IsAllowedProfile(string? profile) => profile?.Trim().ToUpperInvariant() is "EMPLOYEE" or "MANAGER" or "ADMIN";
}

public static class RefurbishedUnitImageUploadPermission
{
    public static bool IsAllowedProfile(string? profile) => profile?.Trim().ToUpperInvariant() is "EMPLOYEE" or "MANAGER" or "ADMIN";
}

public static class RefurbishedUnitImageViewPermission
{
    public static bool IsAllowedProfile(string? profile) => profile?.Trim().ToUpperInvariant() is "EMPLOYEE" or "MANAGER" or "ADMIN";
}
