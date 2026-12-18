using PcHouseStore.Application.Security;

namespace PcHouseStore.Application.Stock.Returns;

public sealed record InspectStockReturnLineCommand(
    long StockReturnId, long StockReturnLineId, string? Disposition,
    EmployeeCredentialChallenge? EmployeeCredentials, Guid IdempotencyKey, int? RestockQuantity = null);

public sealed record StockReturnLineInspectionDto(
    string StockReturnId, string StockReturnLineId, string InspectionStatus,
    string Disposition, DateTime InspectedAtUtc, long InspectedByEmployeeId, string EmployeeNameSnapshot,\n    string? PendingRemainderLineId = null);

public sealed class StockReturnInspectionException(
    string code, string message, int statusCode, Exception? innerException = null)
    : Exception(message, innerException)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
}

public interface IStockReturnInspectionRepository
{
    Task<StockReturnLineInspectionDto> InspectAsync(
        InspectStockReturnLineCommand command, ValidatedEmployee actor,
        CancellationToken cancellationToken = default);
}

public interface IStockReturnInspectionCommandHandler
{
    Task<StockReturnLineInspectionDto> HandleAsync(
        InspectStockReturnLineCommand command, CancellationToken cancellationToken = default);
}
