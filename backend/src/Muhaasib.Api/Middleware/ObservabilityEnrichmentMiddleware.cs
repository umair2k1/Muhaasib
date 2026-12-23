using System.Diagnostics;
using Microsoft.AspNetCore.Mvc.Controllers;
using Muhaasib.Application.Abstractions;
using Serilog.Context;

namespace Muhaasib.Api.Middleware;

/// <summary>
/// Post-authentication middleware that enriches Serilog LogContext with authenticated user/device/tenant
/// and module/action metadata, and emits fault-isolated structured request completion logs (§20.2–§20.4).
/// </summary>
public sealed class ObservabilityEnrichmentMiddleware
{
    private const long SlowRequestThresholdMs = 1000;

    private readonly RequestDelegate _next;
    private readonly ILogger<ObservabilityEnrichmentMiddleware> _logger;

    public ObservabilityEnrichmentMiddleware(RequestDelegate next, ILogger<ObservabilityEnrichmentMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(
        HttpContext context,
        IAccessScope scope,
        IClientRequestContext clientContext,
        IOperationContext operationContext)
    {
        var (module, action) = ResolveModuleAndAction(context);
        var userId = scope.IsAuthenticated && scope.UserId != Guid.Empty ? scope.UserId.ToString() : null;
        var tenantId = scope.HasTenantContext && scope.TenantId != Guid.Empty ? scope.TenantId.ToString() : null;
        var deviceId = RequestAttribution.ResolveDeviceId(scope, clientContext);

        var sw = Stopwatch.StartNew();

        using (LogContext.PushProperty("UserId", userId))
        using (LogContext.PushProperty("TenantId", tenantId))
        using (LogContext.PushProperty("DeviceId", deviceId))
        using (LogContext.PushProperty("Module", module))
        using (LogContext.PushProperty("Action", action))
        {
            try
            {
                await _next(context);
            }
            finally
            {
                sw.Stop();
                EmitRequestLogSafely(context, operationContext, userId, tenantId, deviceId, module, action, sw.ElapsedMilliseconds);
            }
        }
    }

    private void EmitRequestLogSafely(
        HttpContext context,
        IOperationContext operationContext,
        string? userId,
        string? tenantId,
        string? deviceId,
        string? module,
        string? action,
        long elapsedMs)
    {
        try
        {
            var path = context.Request.Path.Value ?? string.Empty;
            if (path.StartsWith("/health", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var statusCode = context.Response.StatusCode;
            var errorCode = context.Items.TryGetValue("ErrorCode", out var ec) ? ec?.ToString() : null;
            var effectiveOperationId = operationContext.OperationId;

            using (LogContext.PushProperty("UserId", userId))
            using (LogContext.PushProperty("TenantId", tenantId))
            using (LogContext.PushProperty("DeviceId", deviceId))
            using (LogContext.PushProperty("OperationId", effectiveOperationId))
            using (LogContext.PushProperty("Module", module))
            using (LogContext.PushProperty("Action", action))
            using (LogContext.PushProperty("StatusCode", statusCode))
            using (LogContext.PushProperty("ErrorCode", errorCode))
            {
                var isRealtimeStream = path.StartsWith("/api/realtime/events", StringComparison.OrdinalIgnoreCase);
                if (statusCode >= 500)
                {
                    _logger.LogError("HTTP {Method} {Endpoint} failed with {StatusCode} in {ElapsedMs} ms",
                        context.Request.Method, path, statusCode, elapsedMs);
                }
                else if (statusCode >= 400 || (!isRealtimeStream && elapsedMs >= SlowRequestThresholdMs))
                {
                    _logger.LogWarning("HTTP {Method} {Endpoint} completed with {StatusCode} in {ElapsedMs} ms",
                        context.Request.Method, path, statusCode, elapsedMs);
                }
                else
                {
                    _logger.LogInformation("HTTP {Method} {Endpoint} completed with {StatusCode} in {ElapsedMs} ms",
                        context.Request.Method, path, statusCode, elapsedMs);
                }
            }
        }
        catch
        {
            // Invariant 17: logging failures must never disrupt an HTTP response.
        }
    }

    private static (string? Module, string? Action) ResolveModuleAndAction(HttpContext context)
    {
        var descriptor = context.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>();
        if (descriptor is not null)
        {
            return (descriptor.ControllerName, descriptor.ActionName);
        }

        var path = context.Request.Path.Value?.Trim('/');
        if (string.IsNullOrWhiteSpace(path))
            return (null, null);

        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length >= 2 && string.Equals(segments[0], "api", StringComparison.OrdinalIgnoreCase))
        {
            return (segments[1], segments.Length >= 3 ? segments[2] : context.Request.Method);
        }

        return (segments[0], context.Request.Method);
    }
}
