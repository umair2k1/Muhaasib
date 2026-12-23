using System.Collections.Concurrent;
using System.Globalization;
using System.Threading.Channels;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Realtime;

namespace Muhaasib.Infrastructure.Realtime;

/// <summary>
/// Thread-safe, tenant-isolated in-memory SSE pub/sub broker for single-business deployments.
/// Tracks monotonic per-tenant sequences and a bounded replay ring buffer for reconnect catch-up.
/// Overflowing slow subscribers are flagged for an explicit resync event rather than blocking writers.
/// </summary>
public sealed class RealtimeEventHub : IRealtimeEventPublisher, IRealtimeEventStream
{
    public const int DefaultBufferSize = 256;
    public const int DefaultSubscriberCapacity = 64;

    private readonly int _bufferSize;
    private readonly int _subscriberCapacity;
    private readonly IBusinessClock _clock;
    private readonly ConcurrentDictionary<Guid, TenantChannelState> _tenants = new();

    public RealtimeEventHub(
        IBusinessClock clock,
        int bufferSize = DefaultBufferSize,
        int subscriberCapacity = DefaultSubscriberCapacity)
    {
        _clock = clock;
        _bufferSize = Math.Max(16, bufferSize);
        _subscriberCapacity = Math.Max(8, subscriberCapacity);
    }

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
            FullMode = BoundedChannelFullMode.Wait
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

        var initialEvent = new RealtimeRefreshEvent(
            EventId: currentSeq.ToString(CultureInfo.InvariantCulture),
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
        List<SubscriberEntry> targets;
        RealtimeRefreshEvent refreshEvent;

        lock (tenantState.SyncRoot)
        {
            var seq = ++tenantState.Sequence;
            refreshEvent = new RealtimeRefreshEvent(
                EventId: seq.ToString(CultureInfo.InvariantCulture),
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

            targets = tenantState.Subscribers.Values
                .Where(sub => CanReceive(sub.Context, branchId))
                .ToList();
        }

        foreach (var target in targets)
        {
            EnqueueForSubscriber(target, refreshEvent);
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

    private void EnqueueForSubscriber(SubscriberEntry target, RealtimeRefreshEvent refreshEvent)
    {
        lock (target.WriteLock)
        {
            if (target.Overflowed)
            {
                var resyncEvent = new RealtimeRefreshEvent(
                    EventId: refreshEvent.EventId,
                    Type: RealtimeEventTypes.Resync,
                    Scopes: [RealtimeEventScopes.All],
                    BranchId: null,
                    SourceDeviceId: null,
                    OccurredAt: refreshEvent.OccurredAt,
                    ResyncRequired: true);
                if (target.Channel.Writer.TryWrite(resyncEvent))
                {
                    target.Overflowed = false;
                }
                return;
            }

            if (!target.Channel.Writer.TryWrite(refreshEvent))
            {
                // Make room for a single resync marker so the slow subscriber always knows to re-fetch.
                target.Channel.Reader.TryRead(out _);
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

    private static bool ResolveMissedEventsLocked(
        TenantChannelState state,
        SubscriberEntry entry,
        string? lastEventId,
        long currentSeq,
        List<RealtimeRefreshEvent> missed)
    {
        if (string.IsNullOrWhiteSpace(lastEventId))
        {
            return true;
        }

        if (!long.TryParse(lastEventId.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var lastSeq))
        {
            return true;
        }

        if (lastSeq > currentSeq)
        {
            // Server restart or sequence reset — client must re-fetch authoritative state.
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
