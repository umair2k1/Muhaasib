using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Suppliers.GetSupplierPayable;

public record GetSupplierPayableQuery(Guid SupplierId) : IRequest<SupplierPayableDto>, IReadOnlyRequest, IRequiresPermission
{
    public string RequiredPermission => "purchases:manage";
}
