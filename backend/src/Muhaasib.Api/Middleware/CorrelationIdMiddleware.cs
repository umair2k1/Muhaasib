using System.Reflection;
using Serilog.Context;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Api.Middleware;

public class CorrelationIdMiddleware
{
    public const string HeaderName = "X-Correlation-ID";
    private static readonly string BackendVersion =
        typeof(CorrelationIdMiddleware).Assembly.GetName().Version?.ToString() ?? "1.0.0";

    private readonly RequestDelegate _next;

    public CorrelationIdMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(
        HttpContext context,
        ICorrelationContextAccessor accessor,
        IClientRequestContext clientContext,
        IOperationContext operationContext)
    {
        var correlationId = context.Request.Headers.TryGetValue(HeaderName, out var incoming)
            && !string.IsNullOrWhiteSpace(incoming)
            && Guid.TryParseExact(incoming, "D", out _)
            ? incoming.ToString()
            : Guid.NewGuid().ToString("D");

        accessor.CorrelationId = correlationId;
        context.Items["CorrelationId"] = correlationId;
        context.Response.Headers[HeaderName] = correlationId;

        if (string.IsNullOrWhiteSpace(operationContext.OperationId) && !string.IsNullOrWhiteSpace(clientContext.OperationId))
        {
            operationContext.OperationId = clientContext.OperationId;
        }

        using (LogContext.PushProperty("CorrelationId", correlationId))
        using (LogContext.PushProperty("OperationId", operationContext.OperationId))
        using (LogContext.PushProperty("DeviceId", clientContext.DeviceId))
        using (LogContext.PushProperty("AppVersion", clientContext.AppVersion))
        using (LogContext.PushProperty("BackendVersion", BackendVersion))
        using (LogContext.PushProperty("Endpoint", context.Request.Path.Value))
        using (LogContext.PushProperty("Method", context.Request.Method))
        using (LogContext.PushProperty("SyncState", clientContext.SyncState))
        using (LogContext.PushProperty("RetryCount", clientContext.RetryCount))
        {
            await _next(context);
        }
    }
}
