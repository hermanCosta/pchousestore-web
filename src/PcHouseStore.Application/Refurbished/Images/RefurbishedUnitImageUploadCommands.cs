using PcHouseStore.Application.Security;

namespace PcHouseStore.Application.Refurbished.Images;

public sealed record UploadRefurbishedUnitImageCommand(long RefurbishedUnitId, byte[] Content, EmployeeCredentialChallenge? EmployeeCredentials);
public sealed record RefurbishedUnitImageUploadedDto(string ImageId, string RefurbishedUnitId, string OriginalContentType, long OriginalLengthBytes, string ProcessedContentType, long ProcessedLengthBytes, int Width, int Height, int DisplayOrder, DateTime UploadedAtUtc);
public sealed class RefurbishedUnitImageUploadException(string code, string message, int statusCode) : Exception(message)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
}
public interface IRefurbishedUnitImageUploadRepository
{
    Task<RefurbishedUnitImageUploadedDto> UploadAsync(long refurbishedUnitId, RefurbishedUnitImageProcessingResult image, ValidatedEmployee actor, CancellationToken cancellationToken = default);
}
public interface IRefurbishedUnitImageUploadCommandHandler
{
    Task<RefurbishedUnitImageUploadedDto> HandleAsync(UploadRefurbishedUnitImageCommand command, CancellationToken cancellationToken = default);
}
public sealed class RefurbishedUnitImageUploadCommandHandler(IRefurbishedUnitImageUploadValidator uploadValidator, IRefurbishedUnitImageProcessor imageProcessor, IEmployeeCredentialChallengeValidator employeeValidator, IRefurbishedUnitImageUploadRepository repository, IShopSessionContext shopSession) : IRefurbishedUnitImageUploadCommandHandler
{
    public async Task<RefurbishedUnitImageUploadedDto> HandleAsync(UploadRefurbishedUnitImageCommand command, CancellationToken cancellationToken = default)
    {
        if (command.RefurbishedUnitId <= 0) throw new RefurbishedUnitImageUploadException("invalid_refurbished_unit_id", "A valid RefurbishedUnit is required.", 400);
        var validation = uploadValidator.Validate(command.Content);
        if (!validation.IsValid) throw new RefurbishedUnitImageUploadException(validation.ErrorCode ?? "invalid_image", validation.ErrorMessage ?? "The image is invalid.", 400);
        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0) throw new RefurbishedUnitImageUploadException("shop_session_required", "An active ShopSession is required.", 401);
        if (command.EmployeeCredentials is null || string.IsNullOrWhiteSpace(command.EmployeeCredentials.EmployeeCode) || string.IsNullOrWhiteSpace(command.EmployeeCredentials.Password))
            throw new RefurbishedUnitImageUploadException("invalid_employee_credentials", "Fresh employee credentials are required.", 401);
        ValidatedEmployee actor;
        try { actor = await employeeValidator.ValidateAsync(command.EmployeeCredentials, shopSession.CompanyId, EmployeeProtectedOperation.RefurbishedUnitImageUpload, cancellationToken); }
        catch (EmployeeCredentialChallengeException exception) { throw new RefurbishedUnitImageUploadException(exception.Code, exception.Message, exception.StatusCode); }
        var processed = imageProcessor.Process(command.Content);
        if (!processed.IsValid) throw new RefurbishedUnitImageUploadException(processed.ErrorCode ?? "invalid_image", processed.ErrorMessage ?? "The image could not be processed.", 422);
        return await repository.UploadAsync(command.RefurbishedUnitId, processed, actor, cancellationToken);
    }
}
