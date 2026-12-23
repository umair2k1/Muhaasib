using Muhaasib.Domain.Platform;

namespace Muhaasib.Application.Abstractions;

/// <summary>
/// Fault-isolated asynchronous queue for persisting structured backend diagnostic logs (§20.4, Invariant 17).
/// Implementations must never block business threads or throw on enqueue/flush failures.
/// </summary>
public interface IDiagnosticLogQueue
{
    void Enqueue(DiagnosticLogEntry entry);
    Task FlushAsync(CancellationToken ct = default);
}
