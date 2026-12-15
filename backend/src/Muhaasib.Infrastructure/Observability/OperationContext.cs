using Muhaasib.Application.Abstractions;

namespace Muhaasib.Infrastructure.Observability;

public sealed class OperationContext : IOperationContext
{
    public string? OperationId { get; set; }
}
