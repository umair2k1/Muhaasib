namespace Muhaasib.Application.Abstractions;

public interface ICorrelationContextAccessor
{
    string CorrelationId { get; set; }
}
