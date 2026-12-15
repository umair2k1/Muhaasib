namespace Muhaasib.Application.Abstractions;

/// <summary>
/// Shared helper to resolve authoritative DeviceId and OperationId attribution across handlers and services.
/// </summary>
public static class RequestAttribution
{
    public const int MaxAttributionLength = 128;

    public static string? ResolveDeviceId(IAccessScope? scope, IClientRequestContext? clientContext)
    {
        return Normalize(scope?.DeviceId) ?? Normalize(clientContext?.DeviceId);
    }

    public static string? ResolveOperationId(IOperationContext? operationContext, IClientRequestContext? clientContext)
    {
        return Normalize(operationContext?.OperationId) ?? Normalize(clientContext?.OperationId);
    }

    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var trimmed = value.Trim();
        return trimmed.Length <= MaxAttributionLength ? trimmed : trimmed[..MaxAttributionLength];
    }
}
