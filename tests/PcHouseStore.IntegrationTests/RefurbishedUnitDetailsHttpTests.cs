using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PcHouseStore.Api;
using PcHouseStore.Application.Refurbished.Details;

namespace PcHouseStore.IntegrationTests;

public sealed class RefurbishedUnitDetailsHttpTests
{
    private const string ShopSessionHeader = "X-Test-Shop-Session";

    [Fact]
    public async Task DetailsEndpoint_RequiresAuthenticatedShopSession()
    {
        var handler = new StubDetailsHandler(CreateDetails());
        using var server = CreateServer(handler);
        using var client = server.CreateClient();

        var response = await client.GetAsync("/api/v1/refurbished-units/42");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(handler.LastRequestedId);
    }

    [Fact]
    public async Task DetailsEndpoint_ReturnsCamelCaseDtoIncludingNestedHistoryAndImageMetadata()
    {
        var handler = new StubDetailsHandler(CreateDetails());
        using var server = CreateServer(handler);
        using var client = server.CreateClient();
        client.DefaultRequestHeaders.Add(ShopSessionHeader, "active");

        var response = await client.GetAsync("/api/v1/refurbished-units/42");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(42, handler.LastRequestedId);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = json.RootElement;
        Assert.Equal("42", root.GetProperty("id").GetString());
        Assert.Equal("REF-000042", root.GetProperty("assetCode").GetString());
        Assert.Equal("2026-12-01", root.GetProperty("acquisitionDate").GetString());
        Assert.Equal(125.5m, root.GetProperty("acquisitionCost").GetDecimal());

        var inspection = root.GetProperty("inspections")[0];
        Assert.Equal("Alex Employee", inspection.GetProperty("employeeName").GetString());
        Assert.Equal("Dublin Central", inspection.GetProperty("shopName").GetString());
        Assert.Equal("v2", inspection.GetProperty("checklistVersion").GetString());
        Assert.Equal("[]", inspection.GetProperty("requiredItemConfigurationSnapshotJson").GetString());

        var image = root.GetProperty("images")[0];
        Assert.Equal("image/webp", image.GetProperty("contentType").GetString());
        Assert.Equal(4096, image.GetProperty("lengthBytes").GetInt64());
        Assert.False(root.TryGetProperty("content", out _));
        Assert.False(root.TryGetProperty("originalBytes", out _));
    }

    [Fact]
    public async Task DetailsEndpoint_ReturnsCompanyScopedNotFoundWhenHandlerFindsNoUnit()
    {
        var handler = new StubDetailsHandler(null);
        using var server = CreateServer(handler);
        using var client = server.CreateClient();
        client.DefaultRequestHeaders.Add(ShopSessionHeader, "active");

        var response = await client.GetAsync("/api/v1/refurbished-units/999");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("refurbished_unit_not_found", json.RootElement.GetProperty("code").GetString());
        Assert.DoesNotContain("999", json.RootElement.GetProperty("detail").GetString() ?? string.Empty);
        Assert.Equal(999, handler.LastRequestedId);
    }

    [Fact]
    public async Task DetailsEndpoint_RejectsNonPositiveIdentifier()
    {
        var handler = new StubDetailsHandler(CreateDetails());
        using var server = CreateServer(handler);
        using var client = server.CreateClient();
        client.DefaultRequestHeaders.Add(ShopSessionHeader, "active");

        var response = await client.GetAsync("/api/v1/refurbished-units/0");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(handler.LastRequestedId);
    }

    [Fact]
    public async Task DetailsEndpoint_DoesNotExposeInternalExceptionDetails()
    {
        var handler = new StubDetailsHandler(CreateDetails()) { ThrowUnexpected = true };
        using var server = CreateServer(handler);
        using var client = server.CreateClient();
        client.DefaultRequestHeaders.Add(ShopSessionHeader, "active");

        var response = await client.GetAsync("/api/v1/refurbished-units/42");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("sensitive-database-detail", body, StringComparison.Ordinal);
        using var json = JsonDocument.Parse(body);
        Assert.Equal("internal_error", json.RootElement.GetProperty("code").GetString());
    }

    private static TestServer CreateServer(StubDetailsHandler handler)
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
                }).AddScheme<AuthenticationSchemeOptions, TestShopAuthenticationHandler>("TestShop", _ => { });
                services.AddAuthorization(options =>
                    options.AddPolicy("ShopApi", policy =>
                        policy.AddAuthenticationSchemes("TestShop").RequireAuthenticatedUser()));
                services.AddSingleton<IRefurbishedUnitDetailsQueryHandler>(handler);
            })
            .Configure(app =>
            {
                app.UseRouting();
                app.UseAuthentication();
                app.UseAuthorization();
                app.UseEndpoints(endpoints => endpoints.MapRefurbishedUnitEndpoints());
            });
        return new TestServer(builder);
    }

    private static RefurbishedUnitDetailsDto CreateDetails() => new(
        "42",
        "REF-000042",
        8,
        "Refurbished Laptop",
        "Computer",
        "LAP-001",
        "Test Brand",
        "Test Model",
        "Manufacturer",
        "SERIAL-42",
        "B",
        "Good",
        "AVAILABLE",
        "PASSED",
        3,
        "Dublin Central",
        new DateOnly(2026, 12, 1),
        125.50m,
        240m,
        "Trade-in",
        null,
        null,
        "Test unit",
        null,
        new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc),
        new DateTime(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc),
        2,
        Array.Empty<RefurbishedUnitAttributeDto>(),
        Array.Empty<RefurbishedUnitAccessoryDto>(),
        Array.Empty<RefurbishedUnitHistoryEntryDto>(),
        Array.Empty<RefurbishedUnitAmountHistoryEntryDto>(),
        Array.Empty<RefurbishedUnitAmountHistoryEntryDto>(),
        [
            new RefurbishedUnitInspectionDto(
                13, 3, 7, "Alex Employee", "Dublin Central", "B", "PASSED", "v2",
                "[]", "[]", "", "[]",
                new DateTime(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc), null)
        ],
        [
            new RefurbishedUnitImageMetadataDto(
                14, "image/webp", 4096, 0,
                new DateTime(2026, 12, 2, 11, 0, 0, DateTimeKind.Utc))
        ]);

    private sealed class StubDetailsHandler(RefurbishedUnitDetailsDto? details)
        : IRefurbishedUnitDetailsQueryHandler
    {
        public long? LastRequestedId { get; private set; }
        public bool ThrowUnexpected { get; init; }

        public Task<RefurbishedUnitDetailsDto?> HandleAsync(
            long refurbishedUnitId,
            CancellationToken cancellationToken = default)
        {
            LastRequestedId = refurbishedUnitId;
            if (ThrowUnexpected) throw new InvalidOperationException("sensitive-database-detail");
            return Task.FromResult(details);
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
            return Task.FromResult(AuthenticateResult.Success(
                new AuthenticationTicket(principal, Scheme.Name)));
        }
    }
}
