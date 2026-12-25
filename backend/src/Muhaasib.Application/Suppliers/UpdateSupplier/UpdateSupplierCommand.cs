using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Suppliers.UpdateSupplier;

public record UpdateSupplierCommand(
    Guid Id,
    string Name,
    string? Phone = null,
    string? Address = null,
    string? BrandOrCategory = null,
    string? Notes = null,
    string? Gstin = null) : IRequest, IRequiresPermission
{
    public string RequiredPermission => "purchases:manage";
}
