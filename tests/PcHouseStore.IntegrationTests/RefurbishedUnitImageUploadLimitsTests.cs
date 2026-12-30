using System.Net;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http;
using PcHouseStore.Api;

namespace PcHouseStore.IntegrationTests;

public sealed class RefurbishedUnitImageUploadLimitsTests
{
    [Fact]
    public async Task MultipartParser_AcceptsOneFileAndTwoCredentialFields()
    {
        var context = CreateMultipartContext(
            "--image-boundary\r\nContent-Disposition: form-data; name=\"employeeCode\"\r\n\r\nemployee-1\r\n" +
            "--image-boundary\r\nContent-Disposition: form-data; name=\"employeePassword\"\r\n\r\nsecret\r\n" +
            "--image-boundary\r\nContent-Disposition: form-data; name=\"file\"; filename=\"unit.png\"\r\nContent-Type: image/png\r\n\r\nPNG\r\n" +
            "--image-boundary--\r\n");

        RefurbishedUnitImageUploadLimits.ConfigureMultipartRequest(context);
        var form = await context.Request.ReadFormAsync();

        Assert.Single(form.Files);
        Assert.Equal("employee-1", form["employeeCode"]);
        Assert.Equal("secret", form["employeePassword"]);
    }

    [Fact]
    public async Task MultipartParser_RejectsMoreThanTwoCredentialFields()
    {
        var context = CreateMultipartContext(
            "--image-boundary\r\nContent-Disposition: form-data; name=\"employeeCode\"\r\n\r\nemployee-1\r\n" +
            "--image-boundary\r\nContent-Disposition: form-data; name=\"employeePassword\"\r\n\r\nsecret\r\n" +
            "--image-boundary\r\nContent-Disposition: form-data; name=\"unexpected\"\r\n\r\nvalue\r\n" +
            "--image-boundary\r\nContent-Disposition: form-data; name=\"file\"; filename=\"unit.png\"\r\nContent-Type: image/png\r\n\r\nPNG\r\n" +
            "--image-boundary--\r\n");

        RefurbishedUnitImageUploadLimits.ConfigureMultipartRequest(context);

        await Assert.ThrowsAsync<InvalidDataException>(() => context.Request.ReadFormAsync());
    }

    [Fact]
    public async Task MultipartParser_RejectsMoreThanEightPartHeaders()
    {
        var headers = string.Concat(Enumerable.Range(1, 8).Select(index => $"X-Test-{index}: value\r\n"));
        var context = CreateMultipartContext(
            "--image-boundary\r\nContent-Disposition: form-data; name=\"employeeCode\"\r\n" +
            headers +
            "\r\nemployee-1\r\n--image-boundary--\r\n");

        RefurbishedUnitImageUploadLimits.ConfigureMultipartRequest(context);

        await Assert.ThrowsAsync<InvalidDataException>(() => context.Request.ReadFormAsync());
    }

    [Fact]
    public async Task ConcurrencyLimiter_AllowsTwoUploadsAndRejectsThirdUntilALeaseIsReleased()
    {
        using var limiter = new ConcurrencyLimiter(RefurbishedUnitImageUploadLimits.CreateConcurrencyLimiterOptions());
        using var first = await limiter.AcquireAsync(1);
        using var second = await limiter.AcquireAsync(1);
        using var rejected = await limiter.AcquireAsync(1);

        Assert.True(first.IsAcquired);
        Assert.True(second.IsAcquired);
        Assert.False(rejected.IsAcquired);

        first.Dispose();
        using var replacement = await limiter.AcquireAsync(1);
        Assert.True(replacement.IsAcquired);
    }

    [Fact]
    public void ConcurrencyPartitionKey_IsTheRemoteClientIp()
    {
        var first = new DefaultHttpContext();
        first.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.10");
        var sameClient = new DefaultHttpContext();
        sameClient.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.10");
        var otherClient = new DefaultHttpContext();
        otherClient.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.11");

        Assert.Equal(
            RefurbishedUnitImageUploadLimits.GetConcurrencyPartitionKey(first),
            RefurbishedUnitImageUploadLimits.GetConcurrencyPartitionKey(sameClient));
        Assert.NotEqual(
            RefurbishedUnitImageUploadLimits.GetConcurrencyPartitionKey(first),
            RefurbishedUnitImageUploadLimits.GetConcurrencyPartitionKey(otherClient));
    }

    private static DefaultHttpContext CreateMultipartContext(string body)
    {
        var context = new DefaultHttpContext();
        context.Request.ContentType = "multipart/form-data; boundary=image-boundary";
        context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        return context;
    }
}
