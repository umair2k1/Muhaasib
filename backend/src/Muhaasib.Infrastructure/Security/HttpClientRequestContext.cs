using Microsoft.AspNetCore.Http;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Infrastructure.Security;

public sealed class HttpClientRequestContext : IClientRequestContext
{
    public const string DeviceIdHeader = "X-Device-Id";
    public const string OperationIdHeader = "X-Operation-Id";
    public const string IdempotencyKeyHeader = "Idempotency-Key";
    public const string AppVersionHeader = "X-App-Version";
    public const string SyncStateHeader = "X-Sync-State";
    public const string RetryCountHeader = "X-Retry-Count";
    public const string OfflineSyncHeader = "X-Offline-Sync";
    public const string SyncModeHeader = "X-Sync-Mode";

    public string? DeviceId { get; }
    public bool IsOfflineSync { get; }
    public string? OperationId { get; }
    public bool HasOversizedOperationId { get; }
    public string? AppVersion { get; }
    public string? SyncState { get; }
    public int? RetryCount { get; }

    public HttpClientRequestContext(IHttpContextAccessor accessor)
    {
        var headers = accessor.HttpContext?.Request.Headers;
        if (headers is null)
        {
            return;
        }

        DeviceId = ReadBoundedHeader(headers, DeviceIdHeader, 128);
        HasOversizedOperationId = IsHeaderOversized(headers, OperationIdHeader, RequestAttribution.MaxAttributionLength);
        OperationId = ReadBoundedHeader(headers, OperationIdHeader, 128)
            ?? ReadBoundedHeader(headers, IdempotencyKeyHeader, 128);
        AppVersion = ReadBoundedHeader(headers, AppVersionHeader, 64);

        if (headers.TryGetValue(OfflineSyncHeader, out var offlineVal))
        {
            var v = offlineVal.ToString().Trim();
            if (string.Equals(v, "true", StringComparison.OrdinalIgnoreCase) || v == "1")
            {
                IsOfflineSync = true;
            }
        }

        if (headers.TryGetValue(SyncModeHeader, out var modeVal))
        {
            var v = modeVal.ToString().Trim();
            if (string.Equals(v, "offline", StringComparison.OrdinalIgnoreCase))
            {
                IsOfflineSync = true;
            }
        }

        SyncState = ReadBoundedHeader(headers, SyncStateHeader, 32)
            ?? (IsOfflineSync ? "offline_sync" : "online");

        if (headers.TryGetValue(RetryCountHeader, out var retryVal)
            && int.TryParse(retryVal.ToString().Trim(), out var parsedRetry)
            && parsedRetry >= 0)
        {
            RetryCount = parsedRetry;
        }
    }

    private static string? ReadBoundedHeader(IHeaderDictionary headers, string name, int maxLen)
    {
        if (!headers.TryGetValue(name, out var raw))
            return null;

        var trimmed = raw.ToString().Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
            return null;

        return trimmed.Length <= maxLen ? trimmed : trimmed[..maxLen];
    }

    private static bool IsHeaderOversized(IHeaderDictionary headers, string name, int maxLen) =>
        headers.TryGetValue(name, out var raw) && raw.ToString().Trim().Length > maxLen;
}
