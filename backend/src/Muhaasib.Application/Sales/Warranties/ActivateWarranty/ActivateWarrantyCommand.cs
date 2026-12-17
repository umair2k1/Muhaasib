using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Sales.Warranties.ActivateWarranty;

public record ActivateWarrantyCommand(
    Guid RegistrationId,
    int? WarrantyMonthsOverride = null) : IRequest<WarrantyRegistrationDto>, IRequiresPermission, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => PermissionCatalog.InventoryManage;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "warranties.activate";
    public bool IdempotencyRequired { get; init; } = false;
}
