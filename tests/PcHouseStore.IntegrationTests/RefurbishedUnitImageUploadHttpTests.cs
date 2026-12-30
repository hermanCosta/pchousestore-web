using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PcHouseStore.Api;
using PcHouseStore.Application.Refurbished.Images;
using PcHouseStore.Application.Refurbished.Inspections;
using PcHouseStore.Application.Refurbished.Registration;

namespace PcHouseStore.IntegrationTests;

public sealed class RefurbishedUnitImageUploadHttpTests
{
    private const string ShopSessionHeader = "X-Test-Shop-Session";
    private const string EmployeeCode = "EMP001";
    private const string EmployeePassword = "employee-secret";

    [Fact]
    public async Task UploadEndpoint_RejectsThirdConcurrentUploadBeforeInvokingHandler()
    {
        var handler = new BlockingImageUploadHandler();
        using var server = CreateServer(handler);
        using var client = server.CreateClient();
        client.DefaultRequestHeaders.Add(ShopSessionHeader, "active");

        var first = client.PostAsync(
            "/api/v1/refurbished-units/41/images",
            CreateMultipartContent(PngBytes(), EmployeeCode, EmployeePassword));
        var second = client.PostAsync(
            "/api/v1/refurbished-units/41/images",
            CreateMultipartContent(PngBytes(), EmployeeCode, EmployeePassword));

        try
        {
            await handler.BothRequestsEntered.WaitAsync(TimeSpan.FromSeconds(5));
            using var thirdContent = CreateMultipartContent(PngBytes(), EmployeeCode, EmployeePassword);
            var third = await client.PostAsync("/api/v1/refurbished-units/41/images", thirdContent);

            Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
            Assert.Equal("60", third.Headers.RetryAfter?.ToString());
            Assert.Equal(2, handler.InvocationCount);
        }
        finally
        {
            handler.Release();
            await Task.WhenAll(first, second);
        }
    }

    [Fact]
    public async Task UploadEndpoint_RequiresAuthenticatedShopSession()
    {
        var handler = new StubImageUploadHandler();
        using var server = CreateServer(handler);
        using var client = server.CreateClient();
        using var content = CreateMultipartContent(PngBytes());

        var response = await client.PostAsync("/api/v1/refurbished-units/41/images", content);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(handler.LastCommand);
    }

    [Fact]
    public async Task UploadEndpoint_ForwardsFreshEmployeeCredentialsAndReturnsCreatedImage()
    {
        var handler = new StubImageUploadHandler();
        using var server = CreateServer(handler);
        using var client = server.CreateClient();
        client.DefaultRequestHeaders.Add(ShopSessionHeader, "active");
        using var content = CreateMultipartContent(PngBytes(), EmployeeCode, EmployeePassword);

        var response = await client.PostAsync("/api/v1/refurbished-units/41/images", content);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(handler.LastCommand);
        Assert.Equal(41, handler.LastCommand.RefurbishedUnitId);
        Assert.Equal(PngBytes(), handler.LastCommand.Content);
        Assert.Equal(EmployeeCode, handler.LastCommand.EmployeeCredentials!.EmployeeCode);
        Assert.Equal(EmployeePassword, handler.LastCommand.EmployeeCredentials.Password);

        var body = await response.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(body);
        Assert.Equal("901", json.RootElement.GetProperty("imageId").GetString());
        Assert.Equal("41", json.RootElement.GetProperty("refurbishedUnitId").GetString());
        Assert.DoesNotContain(EmployeePassword, body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UploadEndpoint_MapsMissingEmployeeCredentialsToUnauthorized()
    {
        var handler = new StubImageUploadHandler();
        using var server = CreateServer(handler);
        using var client = server.CreateClient();
        client.DefaultRequestHeaders.Add(ShopSessionHeader, "active");
        using var content = CreateMultipartContent(PngBytes());

        var response = await client.PostAsync("/api/v1/refurbished-units/41/images", content);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.NotNull(handler.LastCommand);
        Assert.Null(handler.LastCommand.EmployeeCredentials);
        var body = await response.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(body);
        Assert.Equal("invalid_employee_credentials", json.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task UploadEndpoint_MapsRejectedEmployeeCredentialsToUnauthorized()
    {
        var handler = new StubImageUploadHandler();
        using var server = CreateServer(handler);
        using var client = server.CreateClient();
        client.DefaultRequestHeaders.Add(ShopSessionHeader, "active");
        using var content = CreateMultipartContent(PngBytes(), EmployeeCode, "wrong-password");

        var response = await client.PostAsync("/api/v1/refurbished-units/41/images", content);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.NotNull(handler.LastCommand);
        Assert.Equal("wrong-password", handler.LastCommand.EmployeeCredentials!.Password);
        var body = await response.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(body);
        Assert.Equal("employee_credentials_invalid", json.RootElement.GetProperty("code").GetString());
        Assert.DoesNotContain("wrong-password", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UploadEndpoint_RejectsFileLargerThanFiveMegabytesWith413()
    {
        var handler = new StubImageUploadHandler();
        using var server = CreateServer(handler);
        using var client = server.CreateClient();
        client.DefaultRequestHeaders.Add(ShopSessionHeader, "active");
        var oversized = new byte[RefurbishedUnitImageUploadValidator.MaximumUploadBytes + 1];
        using var content = CreateMultipartContent(oversized, EmployeeCode, EmployeePassword);

        var response = await client.PostAsync("/api/v1/refurbished-units/41/images", content);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Null(handler.LastCommand);
        var body = await response.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(body);
        Assert.Equal("file_too_large", json.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task ImageRetrieval_DefaultsToProcessedAndReturnsPrivateNoStoreHeadersAndSha256Etag()
    {
        var queryHandler = new StubImageQueryHandler();
        using var server = CreateServer(new StubImageUploadHandler(), queryHandler);
        using var client = server.CreateClient();
        client.DefaultRequestHeaders.Add(ShopSessionHeader, "active");
        client.DefaultRequestHeaders.Add("X-Employee-Code", EmployeeCode);
        client.DefaultRequestHeaders.Add("X-Employee-Password", EmployeePassword);

        var response = await client.GetAsync("/api/v1/refurbished-units/41/images/901");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(queryHandler.LastQuery);
        Assert.False(queryHandler.LastQuery.Original);
        Assert.True(response.Headers.CacheControl!.Private);
        Assert.True(response.Headers.CacheControl.NoStore);
        Assert.Equal(TimeSpan.Zero, response.Headers.CacheControl.MaxAge);
        Assert.Equal("no-cache", response.Headers.Pragma.ToString());
        Assert.Equal(DateTimeOffset.MinValue, response.Content.Headers.Expires);
        var expectedEtag = $"\"{Convert.ToHexString(queryHandler.ProcessedHash).ToLowerInvariant()}\"";
        Assert.Equal(expectedEtag, response.Headers.ETag!.ToString());
        Assert.True(response.Headers.Contains("X-Content-Type-Options"));
        Assert.Equal("image/webp", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal(queryHandler.ProcessedBytes, await response.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task ImageRetrieval_ExplicitOriginalReturnsOriginalBytesAndContentType()
    {
        var queryHandler = new StubImageQueryHandler();
        using var server = CreateServer(new StubImageUploadHandler(), queryHandler);
        using var client = server.CreateClient();
        client.DefaultRequestHeaders.Add(ShopSessionHeader, "active");
        client.DefaultRequestHeaders.Add("X-Employee-Code", EmployeeCode);
        client.DefaultRequestHeaders.Add("X-Employee-Password", EmployeePassword);

        var response = await client.GetAsync(
            "/api/v1/refurbished-units/41/images/901?representation=original");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(queryHandler.LastQuery);
        Assert.True(queryHandler.LastQuery.Original);
        Assert.Equal("image/png", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal(queryHandler.OriginalBytes, await response.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task ImageRetrieval_RejectsMissingFreshEmployeeCredentials()
    {
        var queryHandler = new StubImageQueryHandler();
        using var server = CreateServer(new StubImageUploadHandler(), queryHandler);
        using var client = server.CreateClient();
        client.DefaultRequestHeaders.Add(ShopSessionHeader, "active");

        var response = await client.GetAsync("/api/v1/refurbished-units/41/images/901");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.NotNull(queryHandler.LastQuery);
        Assert.Equal(string.Empty, queryHandler.LastQuery.EmployeeCredentials!.EmployeeCode);
        Assert.Equal(string.Empty, queryHandler.LastQuery.EmployeeCredentials.Password);
    }

    [Fact]
    public async Task ImageRetrieval_RejectsUnsupportedRepresentationBeforeQuery()
    {
        var queryHandler = new StubImageQueryHandler();
        using var server = CreateServer(new StubImageUploadHandler(), queryHandler);
        using var client = server.CreateClient();
        client.DefaultRequestHeaders.Add(ShopSessionHeader, "active");
        client.DefaultRequestHeaders.Add("X-Employee-Code", EmployeeCode);
        client.DefaultRequestHeaders.Add("X-Employee-Password", EmployeePassword);

        var response = await client.GetAsync(
            "/api/v1/refurbished-units/41/images/901?representation=thumbnail");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(queryHandler.LastQuery);
    }

    [Fact]
    public async Task ImageRetrieval_DoesNotReturnPublicCacheHeaders()
    {
        var queryHandler = new StubImageQueryHandler();
        using var server = CreateServer(new StubImageUploadHandler(), queryHandler);
        using var client = server.CreateClient();
        client.DefaultRequestHeaders.Add(ShopSessionHeader, "active");
        client.DefaultRequestHeaders.Add("X-Employee-Code", EmployeeCode);
        client.DefaultRequestHeaders.Add("X-Employee-Password", EmployeePassword);

        var response = await client.GetAsync(
            "/api/v1/refurbished-units/41/images/901?representation=processed");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.CacheControl?.Public ?? false);
        Assert.Contains("no-store", response.Headers.CacheControl!.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task InspectionEndpoint_RejectsNullChecklistResultEntries()
    {
        var inspectionHandler = new StubInspectionHandler();
        using var server = CreateServer(new StubImageUploadHandler(), inspectionHandler: inspectionHandler);
        using var client = server.CreateClient();
        client.DefaultRequestHeaders.Add(ShopSessionHeader, "active");
        using var content = new StringContent(
            """
            {
              "conditionGradeId": 2,
              "results": [null],
              "employeeCode": "EMP001",
              "employeePassword": "employee-secret"
            }
            """,
            Encoding.UTF8,
            "application/json");

        var response = await client.PostAsync(
            "/api/v1/refurbished-units/41/inspections",
            content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(inspectionHandler.LastCommand);
        var body = await response.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(body);
        Assert.Equal("invalid_request", json.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task RegistrationEndpoint_ForwardsEmployeeCredentialsAndReturnsCreatedDto()
    {
        var registrationHandler = new StubRegistrationHandler();
        using var server = CreateServer(new StubImageUploadHandler(), registrationHandler: registrationHandler);
        using var client = server.CreateClient();
        client.DefaultRequestHeaders.Add(ShopSessionHeader, "active");
        using var content = new StringContent(
            """
            {
              "productCatalogItemId": 81,
              "conditionGradeId": 2,
              "brand": "Test Brand",
              "model": "Model X",
              "manufacturerName": "Maker",
              "serialNumber": "SER-81",
              "acquisitionDate": "2026-12-01",
              "acquisitionCost": 125.50,
              "salePrice": 240.00,
              "acquisitionSource": "Trade-in",
              "attributes": [
                { "definitionId": 5, "textValue": "16 GB" }
              ],
              "accessories": [
                { "name": "Power adapter", "status": "INCLUDED" }
              ],
              "employeeCode": "EMP001",
              "employeePassword": "employee-secret"
            }
            """,
            Encoding.UTF8,
            "application/json");

        var response = await client.PostAsync("/api/v1/refurbished-units", content);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(registrationHandler.LastCommand);
        Assert.Equal(81, registrationHandler.LastCommand.ProductCatalogItemId);
        Assert.Equal("Test Brand", registrationHandler.LastCommand.Brand);
        Assert.Equal("Model X", registrationHandler.LastCommand.Model);
        Assert.Equal(5, registrationHandler.LastCommand.Attributes![0].DefinitionId);
        Assert.Equal("Power adapter", registrationHandler.LastCommand.Accessories![0].Name);
        Assert.Equal(EmployeeCode, registrationHandler.LastCommand.EmployeeCredentials!.EmployeeCode);
        Assert.Equal(EmployeePassword, registrationHandler.LastCommand.EmployeeCredentials.Password);
        var body = await response.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(body);
        Assert.Equal("901", json.RootElement.GetProperty("id").GetString());
        Assert.Equal("REF-000901", json.RootElement.GetProperty("assetCode").GetString());
        Assert.DoesNotContain(EmployeePassword, body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RegistrationEndpoint_RejectsNullNestedAttributeBeforeCallingHandler()
    {
        var registrationHandler = new StubRegistrationHandler();
        using var server = CreateServer(new StubImageUploadHandler(), registrationHandler: registrationHandler);
        using var client = server.CreateClient();
        client.DefaultRequestHeaders.Add(ShopSessionHeader, "active");
        using var content = new StringContent(
            """
            {
              "productCatalogItemId": 81,
              "conditionGradeId": 2,
              "brand": "Test Brand",
              "model": "Model X",
              "acquisitionDate": "2026-12-01",
              "acquisitionCost": 125.50,
              "salePrice": 240.00,
              "attributes": [null],
              "employeeCode": "EMP001",
              "employeePassword": "employee-secret"
            }
            """,
            Encoding.UTF8,
            "application/json");

        var response = await client.PostAsync("/api/v1/refurbished-units", content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(registrationHandler.LastCommand);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("invalid_request", json.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task RegistrationEndpoint_RequiresAuthenticatedShopSession()
    {
        var registrationHandler = new StubRegistrationHandler();
        using var server = CreateServer(new StubImageUploadHandler(), registrationHandler: registrationHandler);
        using var client = server.CreateClient();
        using var content = new StringContent("{}", Encoding.UTF8, "application/json");

        var response = await client.PostAsync("/api/v1/refurbished-units", content);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(registrationHandler.LastCommand);
    }

    [Fact]
    public async Task InspectionEndpoint_ForwardsChecklistResultsAndEmployeeCredentials()
    {
        var inspectionHandler = new StubInspectionHandler();
        using var server = CreateServer(new StubImageUploadHandler(), inspectionHandler: inspectionHandler);
        using var client = server.CreateClient();
        client.DefaultRequestHeaders.Add(ShopSessionHeader, "active");
        using var content = new StringContent(
            """
            {
              "conditionGradeId": 2,
              "knownCosmeticDefects": "Small scratch",
              "notes": "Retested",
              "results": [
                { "itemId": "power", "result": "pass", "notes": "Starts" },
                { "itemId": "display", "result": "not_tested" }
              ],
              "employeeCode": "EMP001",
              "employeePassword": "employee-secret"
            }
            """,
            Encoding.UTF8,
            "application/json");

        var response = await client.PostAsync("/api/v1/refurbished-units/41/inspections", content);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(inspectionHandler.LastCommand);
        Assert.Equal(41, inspectionHandler.LastCommand.RefurbishedUnitId);
        Assert.Equal("power", inspectionHandler.LastCommand.Results![0].ItemId);
        Assert.Equal("pass", inspectionHandler.LastCommand.Results[0].Result);
        Assert.Equal("display", inspectionHandler.LastCommand.Results[1].ItemId);
        Assert.Equal(EmployeeCode, inspectionHandler.LastCommand.EmployeeCredentials!.EmployeeCode);
        Assert.Equal(EmployeePassword, inspectionHandler.LastCommand.EmployeeCredentials.Password);
        var body = await response.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(body);
        Assert.Equal("1", json.RootElement.GetProperty("inspectionId").GetString());
        Assert.Equal("v1", json.RootElement.GetProperty("checklistVersion").GetString());
        Assert.DoesNotContain(EmployeePassword, body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InspectionEndpoint_MapsValidationAndCredentialFailuresWithoutLeakingPassword()
    {
        var inspectionHandler = new StubInspectionHandler
        {
            Failure = new RefurbishedUnitInspectionException(
                "employee_credentials_invalid", "Employee credentials are invalid.", 401)
        };
        using var server = CreateServer(new StubImageUploadHandler(), inspectionHandler: inspectionHandler);
        using var client = server.CreateClient();
        client.DefaultRequestHeaders.Add(ShopSessionHeader, "active");
        using var content = new StringContent(
            """
            {
              "conditionGradeId": 2,
              "results": [{ "itemId": "power", "result": "PASS" }],
              "employeeCode": "EMP001",
              "employeePassword": "employee-secret"
            }
            """,
            Encoding.UTF8,
            "application/json");

        var response = await client.PostAsync("/api/v1/refurbished-units/41/inspections", content);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("employee-secret", body, StringComparison.Ordinal);
        using var json = JsonDocument.Parse(body);
        Assert.Equal("employee_credentials_invalid", json.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task InspectionEndpoint_RequiresAuthenticatedShopSession()
    {
        var inspectionHandler = new StubInspectionHandler();
        using var server = CreateServer(new StubImageUploadHandler(), inspectionHandler: inspectionHandler);
        using var client = server.CreateClient();
        using var content = new StringContent(
            """{ "conditionGradeId": 2, "results": [{ "itemId": "power", "result": "PASS" }] }""",
            Encoding.UTF8,
            "application/json");

        var response = await client.PostAsync("/api/v1/refurbished-units/41/inspections", content);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(inspectionHandler.LastCommand);
    }

    private static TestServer CreateServer(
        IRefurbishedUnitImageUploadCommandHandler handler,
        StubImageQueryHandler? queryHandler = null,
        StubInspectionHandler? inspectionHandler = null,
        StubRegistrationHandler? registrationHandler = null)
    {
        var builder = new WebHostBuilder()
            .ConfigureServices(services =>
            {
                services.AddLogging();
                services.AddRouting();
                services.AddAuthentication(options =>
                {
                    options.DefaultAuthenticateScheme = "TestShop";
                    options.DefaultChallengeScheme = "TestShop";
                }).AddScheme<AuthenticationSchemeOptions, TestShopAuthenticationHandler>(
                    "TestShop", _ => { });
                services.AddAuthorization(options =>
                    options.AddPolicy("ShopApi", policy =>
                        policy.AddAuthenticationSchemes("TestShop").RequireAuthenticatedUser()));
                services.AddRateLimiter(options =>
                {
                    options.AddPolicy("refurbished-image-upload-concurrency", context =>
                        System.Threading.RateLimiting.RateLimitPartition.GetConcurrencyLimiter(
                            RefurbishedUnitImageUploadLimits.GetConcurrencyPartitionKey(context),
                            _ => RefurbishedUnitImageUploadLimits.CreateConcurrencyLimiterOptions()));
                    options.OnRejected = (context, _) =>
                    {
                        context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                        context.HttpContext.Response.Headers.RetryAfter = "60";
                        return ValueTask.CompletedTask;
                    };
                });
                services.AddSingleton<IRefurbishedUnitImageUploadCommandHandler>(handler);
                services.AddSingleton<IRefurbishedUnitImageQueryHandler>(queryHandler ?? new StubImageQueryHandler());
                services.AddSingleton<IRefurbishedUnitInspectionCommandHandler>(inspectionHandler ?? new StubInspectionHandler());
                services.AddSingleton<IRefurbishedUnitRegistrationCommandHandler>(registrationHandler ?? new StubRegistrationHandler());
            })
            .Configure(app =>
            {
                app.UseRouting();
                app.UseRateLimiter();
                app.UseAuthentication();
                app.UseAuthorization();
                app.UseEndpoints(endpoints =>
                {
                    endpoints.MapRefurbishedUnitEndpoints();
                    endpoints.MapRefurbishedUnitInspectionEndpoints();
                });
            });

        return new TestServer(builder);
    }

    private static MultipartFormDataContent CreateMultipartContent(
        byte[] image,
        string? employeeCode = null,
        string? employeePassword = null)
    {
        var content = new MultipartFormDataContent();
        if (employeeCode is not null)
            content.Add(new StringContent(employeeCode), "employeeCode");
        if (employeePassword is not null)
            content.Add(new StringContent(employeePassword), "employeePassword");

        var file = new ByteArrayContent(image);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        content.Add(file, "file", "refurbished-unit.png");
        return content;
    }

    private static byte[] PngBytes() =>
        [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private sealed class BlockingImageUploadHandler : IRefurbishedUnitImageUploadCommandHandler
    {
        private readonly TaskCompletionSource _bothRequestsEntered =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _invocationCount;

        public Task BothRequestsEntered => _bothRequestsEntered.Task;
        public int InvocationCount => Volatile.Read(ref _invocationCount);

        public async Task<RefurbishedUnitImageUploadedDto> HandleAsync(
            UploadRefurbishedUnitImageCommand command,
            CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _invocationCount) == 2)
                _bothRequestsEntered.TrySetResult();

            await _release.Task.WaitAsync(cancellationToken);
            return new RefurbishedUnitImageUploadedDto(
                "901", command.RefurbishedUnitId.ToString(),
                "image/png", command.Content.LongLength,
                "image/webp", 128, 320, 240, 0, DateTime.UtcNow);
        }

        public void Release() => _release.TrySetResult();
    }

    private sealed class StubRegistrationHandler : IRefurbishedUnitRegistrationCommandHandler
    {
        public RegisterRefurbishedUnitCommand? LastCommand { get; private set; }

        public Task<RefurbishedUnitRegisteredDto> HandleAsync(
            RegisterRefurbishedUnitCommand command,
            CancellationToken cancellationToken = default)
        {
            LastCommand = command;
            return Task.FromResult(new RefurbishedUnitRegisteredDto(
                "901", "REF-000901", "AVAILABLE", "NOT_TESTED",
                command.Brand, command.Model, command.AcquisitionDate,
                command.AcquisitionCost, command.SalePrice, DateTime.UtcNow));
        }
    }

    private sealed class StubImageUploadHandler : IRefurbishedUnitImageUploadCommandHandler
    {
        public UploadRefurbishedUnitImageCommand? LastCommand { get; private set; }

        public Task<RefurbishedUnitImageUploadedDto> HandleAsync(
            UploadRefurbishedUnitImageCommand command,
            CancellationToken cancellationToken = default)
        {
            LastCommand = command;
            if (command.EmployeeCredentials is null ||
                string.IsNullOrWhiteSpace(command.EmployeeCredentials.EmployeeCode) ||
                string.IsNullOrWhiteSpace(command.EmployeeCredentials.Password))
                throw new RefurbishedUnitImageUploadException(
                    "invalid_employee_credentials", "Fresh employee credentials are required.", 401);

            if (command.EmployeeCredentials.Password != EmployeePassword)
                throw new RefurbishedUnitImageUploadException(
                    "employee_credentials_invalid", "Employee credentials are invalid.", 401);

            return Task.FromResult(new RefurbishedUnitImageUploadedDto(
                "901", command.RefurbishedUnitId.ToString(),
                "image/png", command.Content.LongLength,
                "image/webp", 128, 320, 240, 1, DateTime.UtcNow));
        }
    }

    private sealed class StubImageQueryHandler : IRefurbishedUnitImageQueryHandler
    {
        public byte[] OriginalBytes { get; } = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        public byte[] ProcessedBytes { get; } = [0x52, 0x49, 0x46, 0x46, 0x57, 0x45, 0x42, 0x50];
        public byte[] OriginalHash { get; }
        public byte[] ProcessedHash { get; }
        public GetRefurbishedUnitImageQuery? LastQuery { get; private set; }

        public StubImageQueryHandler()
        {
            OriginalHash = System.Security.Cryptography.SHA256.HashData(OriginalBytes);
            ProcessedHash = System.Security.Cryptography.SHA256.HashData(ProcessedBytes);
        }

        public Task<RefurbishedUnitImageContentDto?> HandleAsync(
            GetRefurbishedUnitImageQuery query,
            CancellationToken cancellationToken = default)
        {
            LastQuery = query;
            if (query.EmployeeCredentials is null ||
                query.EmployeeCredentials.EmployeeCode != EmployeeCode ||
                query.EmployeeCredentials.Password != EmployeePassword)
                throw new RefurbishedUnitImageQueryException(
                    "employee_credentials_invalid", "Employee credentials are invalid.", 401);

            return Task.FromResult<RefurbishedUnitImageContentDto?>(query.Original
                ? new RefurbishedUnitImageContentDto(OriginalBytes, "image/png", OriginalHash)
                : new RefurbishedUnitImageContentDto(ProcessedBytes, "image/webp", ProcessedHash));
        }
    }

    private sealed class StubInspectionHandler : IRefurbishedUnitInspectionCommandHandler
    {
        public SubmitRefurbishedUnitInspectionCommand? LastCommand { get; private set; }
        public RefurbishedUnitInspectionException? Failure { get; init; }

        public Task<RefurbishedUnitInspectionSubmittedDto> HandleAsync(
            SubmitRefurbishedUnitInspectionCommand command,
            CancellationToken cancellationToken = default)
        {
            LastCommand = command;
            if (Failure is not null) throw Failure;
            return Task.FromResult(new RefurbishedUnitInspectionSubmittedDto(
                "1", command.RefurbishedUnitId.ToString(), "v1", "PASSED", "AVAILABLE", DateTime.UtcNow));
        }
    }

    private sealed class TestShopAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.ContainsKey(ShopSessionHeader))
                return Task.FromResult(AuthenticateResult.NoResult());

            var identity = new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, "test-shop-session")],
                Scheme.Name);
            var principal = new ClaimsPrincipal(identity);
            var ticket = new AuthenticationTicket(principal, Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(ticket));
        }
    }
}
