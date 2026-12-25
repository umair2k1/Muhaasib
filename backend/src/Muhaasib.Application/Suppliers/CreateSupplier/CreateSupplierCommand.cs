using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Suppliers.CreateSupplier;

public record CreateSupplierCommand(
    string Name,
    string? Phone = null,
    string? Address = null,
    string? BrandOrCategory = null,
    string? Notes = null,
    string? Gstin = null) : IRequest<Guid>, IRequiresPermission
{
    public string RequiredPermission => "purchases:manage";
}
