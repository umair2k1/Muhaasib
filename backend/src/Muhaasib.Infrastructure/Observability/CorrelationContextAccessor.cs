using Muhaasib.Application.Abstractions;

namespace Muhaasib.Infrastructure.Observability;

public class CorrelationContextAccessor : ICorrelationContextAccessor
{
    public string CorrelationId { get; set; } = string.Empty;
}
