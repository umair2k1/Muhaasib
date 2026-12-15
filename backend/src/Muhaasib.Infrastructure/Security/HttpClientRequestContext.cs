using Microsoft.AspNetCore.Http;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Infrastructure.Security;

public sealed class HttpClientRequestContext : IClientRequestContext
{
    public const string DeviceIdHeader = "X-Device-Id";
    public const string OfflineSyncHeader = "X-Offline-Sync";
    public const string SyncModeHeader = "X-Sync-Mode";

    public string? DeviceId { get; }
    public bool IsOfflineSync { get; }

    public HttpClientRequestContext(IHttpContextAccessor accessor)
    {
        var headers = accessor.HttpContext?.Request.Headers;
        if (headers is null)
        {
            return;
        }

        if (headers.TryGetValue(DeviceIdHeader, out var rawDeviceId))
        {
            var trimmed = rawDeviceId.ToString().Trim();
            if (!string.IsNullOrWhiteSpace(trimmed))
            {
                DeviceId = trimmed.Length <= 128 ? trimmed : trimmed[..128];
            }
        }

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
    }
}
