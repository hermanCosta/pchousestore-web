using PcHouseStore.Application.Security;

namespace PcHouseStore.Application.Refurbished.Images;

public sealed record GetRefurbishedUnitImageQuery(long RefurbishedUnitId, long ImageId, bool Original, EmployeeCredentialChallenge? EmployeeCredentials);
public sealed record RefurbishedUnitImageContentDto(byte[] Content, string ContentType, byte[] Sha256);
public sealed class RefurbishedUnitImageQueryException(string code, string message, int statusCode) : Exception(message)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
}
public interface IRefurbishedUnitImageQueryRepository
{
    Task<RefurbishedUnitImageContentDto?> GetAsync(long companyId, long shopId, long refurbishedUnitId, long imageId, bool original, CancellationToken cancellationToken = default);
}
public interface IRefurbishedUnitImageQueryHandler
{
    Task<RefurbishedUnitImageContentDto?> HandleAsync(GetRefurbishedUnitImageQuery query, CancellationToken cancellationToken = default);
}
public sealed class RefurbishedUnitImageQueryHandler(IEmployeeCredentialChallengeValidator employeeValidator, IRefurbishedUnitImageQueryRepository repository, IShopSessionContext shopSession) : IRefurbishedUnitImageQueryHandler
{
    public async Task<RefurbishedUnitImageContentDto?> HandleAsync(GetRefurbishedUnitImageQuery query, CancellationToken cancellationToken = default)
    {
        if (query.RefurbishedUnitId <= 0 || query.ImageId <= 0) throw new RefurbishedUnitImageQueryException("invalid_image_reference", "Valid unit and image identifiers are required.", 400);
        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0) throw new RefurbishedUnitImageQueryException("shop_session_required", "An active ShopSession is required.", 401);
        if (query.EmployeeCredentials is null || string.IsNullOrWhiteSpace(query.EmployeeCredentials.EmployeeCode) || string.IsNullOrWhiteSpace(query.EmployeeCredentials.Password))
            throw new RefurbishedUnitImageQueryException("invalid_employee_credentials", "Fresh employee credentials are required.", 401);
        try { await employeeValidator.ValidateAsync(query.EmployeeCredentials, shopSession.CompanyId, EmployeeProtectedOperation.RefurbishedUnitImageView, cancellationToken); }
        catch (EmployeeCredentialChallengeException exception) { throw new RefurbishedUnitImageQueryException(exception.Code, exception.Message, exception.StatusCode); }
        return await repository.GetAsync(shopSession.CompanyId, shopSession.ShopId, query.RefurbishedUnitId, query.ImageId, query.Original, cancellationToken);
    }
}