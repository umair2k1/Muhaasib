using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Suppliers.GetSupplierById;

public record GetSupplierByIdQuery(Guid Id) : IRequest<SupplierDto>, IReadOnlyRequest, IRequiresPermission
{
    public string RequiredPermission => "purchases:manage";
}
