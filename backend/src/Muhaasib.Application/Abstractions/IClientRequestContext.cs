namespace Muhaasib.Application.Abstractions;

/// <summary>
/// Captures client metadata headers (device attribution, offline sync flags) for online-only validation and auditability.
/// </summary>
public interface IClientRequestContext
{
    string? DeviceId { get; }
    bool IsOfflineSync { get; }
    string? OperationId => null;
    bool HasOversizedOperationId => false;
    string? AppVersion => null;
    string? SyncState => null;
    int? RetryCount => null;
}
