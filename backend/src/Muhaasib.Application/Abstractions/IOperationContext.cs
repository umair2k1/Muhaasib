namespace Muhaasib.Application.Abstractions;

/// <summary>
/// Scoped accessor for the current client operation ID (from X-Operation-Id, Idempotency-Key header, or IIdempotentRequest).
/// </summary>
public interface IOperationContext
{
    string? OperationId { get; set; }
}
