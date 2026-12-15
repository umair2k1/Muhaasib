using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Inventory;

namespace Muhaasib.Infrastructure.Observability;

public sealed class OperationContext : IOperationContext
{
    public string? OperationId { get; set; }
    internal List<InventoryMovement> RecordedMovements { get; } = new();
}
