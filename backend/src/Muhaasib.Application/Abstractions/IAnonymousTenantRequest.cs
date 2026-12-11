namespace Muhaasib.Application.Abstractions;

public interface IAnonymousTenantRequest
{
    Guid TenantId { get; }
}
