using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Customers.Crud.CreateCustomer;

public record CreateCustomerCommand(
    string Name,
    string? Phone = null,
    string? Gstin = null) : IRequest<Guid>, IRequiresPermission
{
    public string RequiredPermission => "pos:checkout";
}
