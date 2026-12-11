using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace PcHouseStore.Infrastructure.Persistence.Queries;

public sealed class ServiceOrderHistoryCursor(IDataProtectionProvider protectionProvider)
{
    private const string Ordering = "createdAtUtc:desc,id:desc";
    private const int CurrentVersion = 2;
    private readonly IDataProtector protector = protectionProvider.CreateProtector(
        "PcHouseStore.ServiceOrderHistory.KeysetCursor.v2");

    internal string Protect(
        long companyId,
        long serviceOrderId,
        NormalizedServiceOrderHistoryQueryFilter filter,
        DateTime lastCreatedAtUtc,
        long lastId)
    {
        var payload = new CursorPayload(
            CurrentVersion,
            companyId,
            serviceOrderId,
            Ordering,
            filter.CursorBinding,
            DateTime.SpecifyKind(lastCreatedAtUtc, DateTimeKind.Utc),
            lastId);
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload));
        return Base64UrlEncode(protector.Protect(bytes));
    }

    internal CursorBoundary Unprotect(
        string cursor,
        long companyId,
        long serviceOrderId,
        NormalizedServiceOrderHistoryQueryFilter filter)
    {
        try
        {
            var payloadBytes = protector.Unprotect(Base64UrlDecode(cursor));
            var payload = JsonSerializer.Deserialize<CursorPayload>(payloadBytes);
            if (payload is null ||
                payload.Version != CurrentVersion ||
                payload.CompanyId != companyId ||
                payload.ServiceOrderId != serviceOrderId ||
                payload.Ordering != Ordering ||
                payload.FilterBinding != filter.CursorBinding ||
                payload.LastId <= 0 ||
                payload.LastCreatedAtUtc.Kind != DateTimeKind.Utc)
            {
                throw new InvalidServiceOrderHistoryCursorException();
            }

            return new CursorBoundary(payload.LastCreatedAtUtc, payload.LastId);
        }
        catch (InvalidServiceOrderHistoryCursorException)
        {
            throw;
        }
        catch (Exception exception) when (exception is FormatException or CryptographicException or JsonException or ArgumentException)
        {
            throw new InvalidServiceOrderHistoryCursorException();
        }
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Base64UrlDecode(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Any(character =>
                !(character is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_')))
        {
            throw new FormatException("Invalid base64url cursor.");
        }

        var normalized = value.Replace('-', '+').Replace('_', '/');
        normalized = normalized.PadRight(normalized.Length + ((4 - normalized.Length % 4) % 4), '=');
        return Convert.FromBase64String(normalized);
    }

    private sealed record CursorPayload(
        int Version,
        long CompanyId,
        long ServiceOrderId,
        string Ordering,
        string FilterBinding,
        DateTime LastCreatedAtUtc,
        long LastId);
}

internal sealed record CursorBoundary(DateTime CreatedAtUtc, long Id);
