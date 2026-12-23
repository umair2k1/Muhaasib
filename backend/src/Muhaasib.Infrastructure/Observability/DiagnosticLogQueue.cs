using System.Threading.Channels;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Platform;

namespace Muhaasib.Infrastructure.Observability;

/// <summary>
/// Bounded non-blocking in-memory queue for diagnostic log entries.
/// Drops oldest entries under extreme backpressure so business requests never wait.
/// </summary>
public sealed class DiagnosticLogQueue : IDiagnosticLogQueue
{
    private const int DefaultCapacity = 4096;
    private readonly Channel<DiagnosticLogEntry> _channel;
    private readonly SemaphoreSlim _flushLock = new(1, 1);
    private Func<CancellationToken, Task>? _flushHandler;

    public DiagnosticLogQueue(int capacity = DefaultCapacity)
    {
        _channel = Channel.CreateBounded<DiagnosticLogEntry>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });
    }

    internal ChannelReader<DiagnosticLogEntry> Reader => _channel.Reader;

    internal void RegisterFlushHandler(Func<CancellationToken, Task> handler)
    {
        Volatile.Write(ref _flushHandler, handler);
    }

    public void Enqueue(DiagnosticLogEntry entry)
    {
        try
        {
            _channel.Writer.TryWrite(entry);
        }
        catch
        {
            // Invariant 17: logging failures must never throw or block business execution.
        }
    }

    public async Task FlushAsync(CancellationToken ct = default)
    {
        var handler = Volatile.Read(ref _flushHandler);
        if (handler is null)
            return;

        if (!await _flushLock.WaitAsync(TimeSpan.FromMilliseconds(500), ct))
            return;

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(2));
            await handler(timeoutCts.Token);
        }
        catch
        {
            // Invariant 17: flush failures must never break reads or business operations.
        }
        finally
        {
            _flushLock.Release();
        }
    }
}
