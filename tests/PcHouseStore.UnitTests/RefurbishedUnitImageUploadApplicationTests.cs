using PcHouseStore.Application.Refurbished.Images;
using PcHouseStore.Application.Security;

namespace PcHouseStore.UnitTests;

public sealed class RefurbishedUnitImageUploadApplicationTests
{
    [Theory]
    [InlineData("EMPLOYEE", true)]
    [InlineData("MANAGER", true)]
    [InlineData("ADMIN", true)]
    [InlineData("TECHNICIAN", false)]
    [InlineData("CUSTOMER", false)]
    [InlineData(null, false)]
    public void ImageUploadAndViewPermissions_AllowOnlyCurrentEmployeeProfiles(string? profile, bool expected)
    {
        Assert.Equal(expected, RefurbishedUnitImageUploadPermission.IsAllowedProfile(profile));
        Assert.Equal(expected, RefurbishedUnitImageViewPermission.IsAllowedProfile(profile));
    }

    [Fact]
    public async Task UploadHandler_ValidatesFreshCredentialsAndPersistsBothRepresentations()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingUploadRepository();
        var processor = new CapturingImageProcessor();
        var handler = new RefurbishedUnitImageUploadCommandHandler(
            new RefurbishedUnitImageUploadValidator(),
            processor,
            employeeValidator,
            repository,
            new TestShopSession(71, 82));

        var result = await handler.HandleAsync(ValidUploadCommand());

        Assert.Equal(EmployeeProtectedOperation.RefurbishedUnitImageUpload, employeeValidator.Operation);
        Assert.Equal(71, employeeValidator.CompanyId);
        Assert.Equal(91, repository.Actor!.EmployeeId);
        Assert.Equal(123, repository.UnitId);
        Assert.Same(processor.Result, repository.Image);
        Assert.Equal("image/png", result.OriginalContentType);
        Assert.Equal("image/webp", result.ProcessedContentType);
        Assert.Equal(1, processor.CallCount);
        Assert.Equal(1, repository.CallCount);
    }

    [Fact]
    public async Task UploadHandler_RejectsMissingCredentialsBeforeCredentialValidationOrProcessing()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingUploadRepository();
        var processor = new CapturingImageProcessor();
        var handler = new RefurbishedUnitImageUploadCommandHandler(
            new RefurbishedUnitImageUploadValidator(),
            processor,
            employeeValidator,
            repository,
            new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<RefurbishedUnitImageUploadException>(() =>
            handler.HandleAsync(ValidUploadCommand() with { EmployeeCredentials = null }));

        Assert.Equal("invalid_employee_credentials", exception.Code);
        Assert.Equal(401, exception.StatusCode);
        Assert.False(employeeValidator.Called);
        Assert.Equal(0, processor.CallCount);
        Assert.Equal(0, repository.CallCount);
    }

    [Fact]
    public async Task UploadHandler_RejectsMissingShopSessionBeforeCredentialValidation()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingUploadRepository();
        var handler = new RefurbishedUnitImageUploadCommandHandler(
            new RefurbishedUnitImageUploadValidator(),
            new CapturingImageProcessor(),
            employeeValidator,
            repository,
            new TestShopSession(71, 0));

        var exception = await Assert.ThrowsAsync<RefurbishedUnitImageUploadException>(() =>
            handler.HandleAsync(ValidUploadCommand()));

        Assert.Equal("shop_session_required", exception.Code);
        Assert.Equal(401, exception.StatusCode);
        Assert.False(employeeValidator.Called);
        Assert.Equal(0, repository.CallCount);
    }

    [Fact]
    public async Task UploadHandler_RejectsInvalidSignatureBeforeCredentialValidation()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingUploadRepository();
        var processor = new CapturingImageProcessor();
        var handler = new RefurbishedUnitImageUploadCommandHandler(
            new RefurbishedUnitImageUploadValidator(),
            processor,
            employeeValidator,
            repository,
            new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<RefurbishedUnitImageUploadException>(() =>
            handler.HandleAsync(ValidUploadCommand() with { Content = [1, 2, 3] }));

        Assert.Equal("unsupported_or_invalid_image", exception.Code);
        Assert.False(employeeValidator.Called);
        Assert.Equal(0, processor.CallCount);
        Assert.Equal(0, repository.CallCount);
    }

    [Fact]
    public async Task UploadHandler_MapsCredentialFailureAndDoesNotPersistImage()
    {
        var employeeValidator = new CapturingEmployeeValidator
        {
            Failure = new EmployeeCredentialChallengeException(
                "employee_profile_not_authorized",
                "Employee profile is not authorized.",
                403)
        };
        var repository = new CapturingUploadRepository();
        var processor = new CapturingImageProcessor();
        var handler = new RefurbishedUnitImageUploadCommandHandler(
            new RefurbishedUnitImageUploadValidator(),
            processor,
            employeeValidator,
            repository,
            new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<RefurbishedUnitImageUploadException>(() =>
            handler.HandleAsync(ValidUploadCommand()));

        Assert.Equal("employee_profile_not_authorized", exception.Code);
        Assert.Equal(403, exception.StatusCode);
        Assert.Equal(0, processor.CallCount);
        Assert.Equal(0, repository.CallCount);
    }

    [Fact]
    public async Task ImageQueryHandler_ValidatesFreshCredentialsAndUsesAuthenticatedCompanyAndShop()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingImageQueryRepository();
        var handler = new RefurbishedUnitImageQueryHandler(
            employeeValidator,
            repository,
            new TestShopSession(71, 82));
        var expected = new RefurbishedUnitImageContentDto([1, 2, 3], "image/webp", new byte[32]);
        repository.Result = expected;

        var result = await handler.HandleAsync(new GetRefurbishedUnitImageQuery(
            123, 456, false, Credentials()));

        Assert.Same(expected, result);
        Assert.Equal(EmployeeProtectedOperation.RefurbishedUnitImageView, employeeValidator.Operation);
        Assert.Equal(71, employeeValidator.CompanyId);
        Assert.Equal((71L, 82L, 123L, 456L, false), repository.Arguments);
    }

    private static UploadRefurbishedUnitImageCommand ValidUploadCommand() =>
        new(123, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A],
            Credentials());

    private static EmployeeCredentialChallenge Credentials() => new("employee", "secret");

    private sealed class TestShopSession(long companyId, long shopId) : IShopSessionContext
    {
        public long CompanyId { get; } = companyId;
        public long ShopId { get; } = shopId;
    }

    private sealed class CapturingEmployeeValidator : IEmployeeCredentialChallengeValidator
    {
        public bool Called { get; private set; }
        public long CompanyId { get; private set; }
        public EmployeeProtectedOperation Operation { get; private set; }
        public EmployeeCredentialChallengeException? Failure { get; init; }

        public Task<ValidatedEmployee> ValidateAsync(
            EmployeeCredentialChallenge challenge,
            long companyId,
            EmployeeProtectedOperation operation,
            CancellationToken cancellationToken = default)
        {
            Called = true;
            CompanyId = companyId;
            Operation = operation;
            if (Failure is not null)
                throw Failure;
            return Task.FromResult(new ValidatedEmployee(91, "Verified Employee", "EMPLOYEE"));
        }
    }

    private sealed class CapturingImageProcessor : IRefurbishedUnitImageProcessor
    {
        public int CallCount { get; private set; }
        public RefurbishedUnitImageProcessingResult Result { get; } = new(
            true, [0x89, 0x50, 0x4E, 0x47], "image/png",
            [0x52, 0x49, 0x46, 0x46], "image/webp",
            1, 1, new byte[32], new byte[32], null, null);

        public RefurbishedUnitImageProcessingResult Process(ReadOnlyMemory<byte> originalContent)
        {
            CallCount++;
            return Result;
        }
    }

    private sealed class CapturingUploadRepository : IRefurbishedUnitImageUploadRepository
    {
        public int CallCount { get; private set; }
        public long UnitId { get; private set; }
        public RefurbishedUnitImageProcessingResult? Image { get; private set; }
        public ValidatedEmployee? Actor { get; private set; }

        public Task<RefurbishedUnitImageUploadedDto> UploadAsync(
            long refurbishedUnitId,
            RefurbishedUnitImageProcessingResult image,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            UnitId = refurbishedUnitId;
            Image = image;
            Actor = actor;
            return Task.FromResult(new RefurbishedUnitImageUploadedDto(
                "456", refurbishedUnitId.ToString(), "image/png", 4,
                "image/webp", 4, 1, 1, 0, DateTime.UtcNow));
        }
    }

    private sealed class CapturingImageQueryRepository : IRefurbishedUnitImageQueryRepository
    {
        public (long CompanyId, long ShopId, long UnitId, long ImageId, bool Original) Arguments { get; private set; }
        public RefurbishedUnitImageContentDto? Result { get; set; }

        public Task<RefurbishedUnitImageContentDto?> GetAsync(
            long companyId,
            long shopId,
            long refurbishedUnitId,
            long imageId,
            bool original,
            CancellationToken cancellationToken = default)
        {
            Arguments = (companyId, shopId, refurbishedUnitId, imageId, original);
            return Task.FromResult(Result);
        }
    }
}
