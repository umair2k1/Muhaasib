using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Threading.Channels;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Realtime;

namespace Muhaasib.Infrastructure.Realtime;

/// <summary>
/// Thread-safe, tenant-isolated in-memory SSE pub/sub broker for single-business deployments.
/// Tracks per-hub generation + monotonic per-tenant sequences and a bounded replay ring buffer
/// for reconnect catch-up. Fan-out occurs inside the tenant lock so sequence delivery order is
/// strictly monotonic. Overflowing slow subscribers receive an explicit resync marker.
/// </summary>
public sealed class RealtimeEventHub : IRealtimeEventPublisher, IRealtimeEventStream
{
    public const int DefaultBufferSize = 256;
    public const int DefaultSubscriberCapacity = 64;

    private static readonly Meter RealtimeMeter = new("Muhaasib.Realtime", "1.0.0");
    private static readonly Counter<long> DroppedEventsCounter = RealtimeMeter.CreateCounter<long>(
        "realtime_subscriber_dropped_events_total",
        "count",
        "Total realtime refresh events dropped due to slow subscribers");

    private readonly int _bufferSize;
    private readonly int _subscriberCapacity;
    private readonly IBusinessClock _clock;
    private readonly string _hubGeneration;
    private readonly ConcurrentDictionary<Guid, TenantChannelState> _tenants = new();

    public RealtimeEventHub(
        IBusinessClock clock,
        int bufferSize = DefaultBufferSize,
        int subscriberCapacity = DefaultSubscriberCapacity,
        string? hubGeneration = null)
    {
        _clock = clock;
        _bufferSize = Math.Max(16, bufferSize);
        _subscriberCapacity = Math.Max(8, subscriberCapacity);
        _hubGeneration = string.IsNullOrWhiteSpace(hubGeneration)
            ? Guid.NewGuid().ToString("N")[..8]
            : hubGeneration.Trim();
    }

    public string HubGeneration => _hubGeneration;

    public RealtimeSubscriptionHandle Subscribe(
        RealtimeSubscriptionContext context,
        string? lastEventId,
        CancellationToken ct)
    {
        var tenantState = _tenants.GetOrAdd(context.TenantId, _ => new TenantChannelState());
        var subscriberId = Guid.NewGuid();
        var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var channel = Channel.CreateBounded<RealtimeRefreshEvent>(new BoundedChannelOptions(_subscriberCapacity)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.DropOldest
        });

        var entry = new SubscriberEntry(subscriberId, context, channel, linkedCts);
        long currentSeq;
        List<RealtimeRefreshEvent> missed = new();
        bool resyncRequired;

        lock (tenantState.SyncRoot)
        {
            currentSeq = tenantState.Sequence;
            resyncRequired = ResolveMissedEventsLocked(tenantState, entry, lastEventId, currentSeq, missed);
            tenantState.Subscribers[subscriberId] = entry;
        }

        // Do not checkpoint past buffered replay events until they are actually flushed to the wire.
        var initialCursor = missed.Count > 0
            ? lastEventId!.Trim()
            : FormatEventId(currentSeq);

        var initialEvent = new RealtimeRefreshEvent(
            EventId: initialCursor,
            Type: RealtimeEventTypes.Connected,
            Scopes: resyncRequired ? [RealtimeEventScopes.All] : [],
            BranchId: context.FilterBranchId,
            SourceDeviceId: null,
            OccurredAt: _clock.UtcNow,
            ResyncRequired: resyncRequired);

        return new RealtimeSubscriptionHandle(
            reader: channel.Reader,
            initialEvent: initialEvent,
            missedEvents: missed,
            disconnectToken: linkedCts.Token,
            onDispose: () => Unsubscribe(context.TenantId, subscriberId, linkedCts, channel));
    }

    public void Publish(
        Guid tenantId,
        IReadOnlyList<string> scopes,
        Guid? branchId,
        string? sourceDeviceId,
        DateTimeOffset occurredAt)
    {
        if (tenantId == Guid.Empty || scopes.Count == 0)
        {
            return;
        }

        var normalizedScopes = scopes
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

        if (normalizedScopes.Length == 0)
        {
            return;
        }

        var tenantState = _tenants.GetOrAdd(tenantId, _ => new TenantChannelState());

        // Deliver inside SyncRoot so subscribers observe strictly monotonic sequence ordering.
        // EnqueueForSubscriber only takes per-subscriber WriteLock and uses non-blocking TryWrite/TryRead.
        lock (tenantState.SyncRoot)
        {
            var seq = ++tenantState.Sequence;
            var refreshEvent = new RealtimeRefreshEvent(
                EventId: FormatEventId(seq),
                Type: RealtimeEventTypes.Refresh,
                Scopes: normalizedScopes,
                BranchId: branchId,
                SourceDeviceId: sourceDeviceId,
                OccurredAt: occurredAt,
                ResyncRequired: false);

            tenantState.Buffer.Enqueue((seq, refreshEvent));
            while (tenantState.Buffer.Count > _bufferSize)
            {
                tenantState.Buffer.Dequeue();
            }

            foreach (var target in tenantState.Subscribers.Values)
            {
                if (CanReceive(target.Context, branchId))
                {
                    EnqueueForSubscriber(target, refreshEvent);
                }
            }
        }
    }

    public void DisconnectUser(Guid userId)
    {
        if (userId == Guid.Empty)
        {
            return;
        }

        var toDisconnect = new List<SubscriberEntry>();
        foreach (var (_, tenantState) in _tenants)
        {
            lock (tenantState.SyncRoot)
            {
                var matches = tenantState.Subscribers.Values
                    .Where(s => s.Context.UserId == userId)
                    .ToList();
                foreach (var match in matches)
                {
                    tenantState.Subscribers.Remove(match.Id);
                    toDisconnect.Add(match);
                }
            }
        }

        foreach (var entry in toDisconnect)
        {
            CancelEntry(entry);
        }
    }

    public void DisconnectDevice(Guid tenantId, string deviceId)
    {
        if (tenantId == Guid.Empty || string.IsNullOrWhiteSpace(deviceId))
        {
            return;
        }

        if (!_tenants.TryGetValue(tenantId, out var tenantState))
        {
            return;
        }

        List<SubscriberEntry> toDisconnect;
        lock (tenantState.SyncRoot)
        {
            toDisconnect = tenantState.Subscribers.Values
                .Where(s => string.Equals(s.Context.DeviceId, deviceId, StringComparison.Ordinal))
                .ToList();
            foreach (var match in toDisconnect)
            {
                tenantState.Subscribers.Remove(match.Id);
            }
        }

        foreach (var entry in toDisconnect)
        {
            CancelEntry(entry);
        }
    }

    private string FormatEventId(long sequence)
        => $"{_hubGeneration}:{sequence.ToString(CultureInfo.InvariantCulture)}";

    private bool TryParseEventId(string? raw, out long sequence)
    {
        sequence = 0;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var trimmed = raw.Trim();
        var sep = trimmed.IndexOf(':');
        if (sep <= 0 || sep >= trimmed.Length - 1)
        {
            return false;
        }

        var generation = trimmed[..sep];
        if (!string.Equals(generation, _hubGeneration, StringComparison.Ordinal))
        {
            return false;
        }

        return long.TryParse(trimmed[(sep + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out sequence);
    }

    private void EnqueueForSubscriber(SubscriberEntry target, RealtimeRefreshEvent refreshEvent)
    {
        lock (target.WriteLock)
        {
            if (target.Overflowed || target.Channel.Reader.Count >= _subscriberCapacity)
            {
                DroppedEventsCounter.Add(1);
                var resyncEvent = new RealtimeRefreshEvent(
                    EventId: refreshEvent.EventId,
                    Type: RealtimeEventTypes.Resync,
                    Scopes: [RealtimeEventScopes.All],
                    BranchId: null,
                    SourceDeviceId: null,
                    OccurredAt: refreshEvent.OccurredAt,
                    ResyncRequired: true);
                target.Overflowed = !target.Channel.Writer.TryWrite(resyncEvent);
                return;
            }

            if (!target.Channel.Writer.TryWrite(refreshEvent))
            {
                DroppedEventsCounter.Add(1);
                var resyncEvent = new RealtimeRefreshEvent(
                    EventId: refreshEvent.EventId,
                    Type: RealtimeEventTypes.Resync,
                    Scopes: [RealtimeEventScopes.All],
                    BranchId: null,
                    SourceDeviceId: null,
                    OccurredAt: refreshEvent.OccurredAt,
                    ResyncRequired: true);
                target.Overflowed = !target.Channel.Writer.TryWrite(resyncEvent);
            }
        }
    }

    private void Unsubscribe(
        Guid tenantId,
        Guid subscriberId,
        CancellationTokenSource linkedCts,
        Channel<RealtimeRefreshEvent> channel)
    {
        if (_tenants.TryGetValue(tenantId, out var tenantState))
        {
            lock (tenantState.SyncRoot)
            {
                tenantState.Subscribers.Remove(subscriberId);
            }
        }

        channel.Writer.TryComplete();
        linkedCts.Dispose();
    }

    private static void CancelEntry(SubscriberEntry entry)
    {
        entry.Channel.Writer.TryComplete();
        try
        {
            entry.DisconnectCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already unsubscribed concurrently.
        }
    }

    private bool ResolveMissedEventsLocked(
        TenantChannelState state,
        SubscriberEntry entry,
        string? lastEventId,
        long currentSeq,
        List<RealtimeRefreshEvent> missed)
    {
        if (!TryParseEventId(lastEventId, out var lastSeq))
        {
            return true;
        }

        if (lastSeq > currentSeq)
        {
            return true;
        }

        if (lastSeq == currentSeq)
        {
            return false;
        }

        if (state.Buffer.Count == 0)
        {
            return true;
        }

        var oldestSeq = state.Buffer.Peek().Sequence;
        if (lastSeq < oldestSeq - 1)
        {
            return true;
        }

        foreach (var (seq, evt) in state.Buffer)
        {
            if (seq > lastSeq && CanReceive(entry.Context, evt.BranchId))
            {
                missed.Add(evt);
            }
        }

        return false;
    }

    private static bool CanReceive(RealtimeSubscriptionContext context, Guid? eventBranchId)
    {
        if (!eventBranchId.HasValue)
        {
            return true;
        }

        var branchId = eventBranchId.Value;
        if (context.FilterBranchId.HasValue && context.FilterBranchId.Value != branchId)
        {
            return false;
        }

        return context.AllBranches || context.AllowedBranchIds.Contains(branchId);
    }

    private sealed class TenantChannelState
    {
        public readonly object SyncRoot = new();
        public long Sequence;
        public readonly Queue<(long Sequence, RealtimeRefreshEvent Event)> Buffer = new();
        public readonly Dictionary<Guid, SubscriberEntry> Subscribers = new();
    }

    private sealed class SubscriberEntry
    {
        public SubscriberEntry(
            Guid id,
            RealtimeSubscriptionContext context,
            Channel<RealtimeRefreshEvent> channel,
            CancellationTokenSource disconnectCts)
        {
            Id = id;
            Context = context;
            Channel = channel;
            DisconnectCts = disconnectCts;
        }

        public Guid Id { get; }
        public RealtimeSubscriptionContext Context { get; }
        public Channel<RealtimeRefreshEvent> Channel { get; }
        public CancellationTokenSource DisconnectCts { get; }
        public readonly object WriteLock = new();
        public bool Overflowed;
    }
}
