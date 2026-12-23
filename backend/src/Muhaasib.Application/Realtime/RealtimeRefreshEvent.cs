using System.Threading.Channels;

namespace Muhaasib.Application.Realtime;

/// <summary>
/// Canonical SSE event names emitted by GET /api/realtime/events.
/// </summary>
public static class RealtimeEventTypes
{
    public const string Connected = "connected";
    public const string Refresh = "refresh";
    public const string Resync = "resync";
}

/// <summary>
/// Coarse domain scopes included in display-trigger refresh events.
/// Clients treat scopes solely as invalidation hints and re-fetch authoritative state via REST.
/// </summary>
public static class RealtimeEventScopes
{
    public const string All = "all";
    public const string Inventory = "inventory";
    public const string Catalog = "catalog";
    public const string Sales = "sales";
    public const string Customers = "customers";
    public const string Approvals = "approvals";
    public const string Suppliers = "suppliers";
    public const string Savings = "savings";
    public const string Wasooli = "wasooli";
    public const string Expenses = "expenses";
    public const string Advances = "advances";
    public const string Liabilities = "liabilities";
    public const string Cash = "cash";
    public const string OpeningBalances = "opening_balances";
    public const string Branches = "branches";
    public const string Devices = "devices";
    public const string Settings = "settings";
    public const string Sync = "sync";
}

/// <summary>
/// Display-trigger-only push payload emitted after database transactions commit (invariant 22).
/// Intentionally carries zero financial amounts, stock quantities, balances, or PII.
/// </summary>
public sealed record RealtimeRefreshEvent(
    string EventId,
    string Type,
    IReadOnlyList<string> Scopes,
    Guid? BranchId,
    string? SourceDeviceId,
    DateTimeOffset OccurredAt,
    bool ResyncRequired = false);

/// <summary>
/// Live-DB-verified subscription context scoped strictly to one business tenant.
/// </summary>
public sealed record RealtimeSubscriptionContext(
    Guid TenantId,
    Guid UserId,
    string DeviceId,
    bool AllBranches,
    IReadOnlySet<Guid> AllowedBranchIds,
    Guid? FilterBranchId,
    DateTimeOffset? TokenExpiresAt);

/// <summary>
/// Publishes post-commit refresh notifications and disconnects revoked users/devices.
/// Backed by an in-memory hub for single-business deployments; can be backed by
/// PostgreSQL LISTEN/NOTIFY or a shared broker if multi-replica scaling is introduced.
/// </summary>
public interface IRealtimeEventPublisher
{
    void Publish(
        Guid tenantId,
        IReadOnlyList<string> scopes,
        Guid? branchId,
        string? sourceDeviceId,
        DateTimeOffset occurredAt);

    void DisconnectUser(Guid userId);

    void DisconnectDevice(Guid tenantId, string deviceId);
}

/// <summary>
/// Active SSE subscription handle. Dispose to unsubscribe and release channel resources.
/// </summary>
public sealed class RealtimeSubscriptionHandle : IDisposable
{
    private readonly Action _onDispose;
    private int _disposed;

    public RealtimeSubscriptionHandle(
        ChannelReader<RealtimeRefreshEvent> reader,
        RealtimeRefreshEvent initialEvent,
        IReadOnlyList<RealtimeRefreshEvent> missedEvents,
        CancellationToken disconnectToken,
        Action onDispose)
    {
        Reader = reader;
        InitialEvent = initialEvent;
        MissedEvents = missedEvents;
        DisconnectToken = disconnectToken;
        _onDispose = onDispose;
    }

    public ChannelReader<RealtimeRefreshEvent> Reader { get; }
    public RealtimeRefreshEvent InitialEvent { get; }
    public IReadOnlyList<RealtimeRefreshEvent> MissedEvents { get; }
    public CancellationToken DisconnectToken { get; }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _onDispose();
        }
    }
}

/// <summary>
/// Subscribes an authenticated, live-verified client to business-scoped refresh events.
/// </summary>
public interface IRealtimeEventStream
{
    RealtimeSubscriptionHandle Subscribe(
        RealtimeSubscriptionContext context,
        string? lastEventId,
        CancellationToken ct);
}
