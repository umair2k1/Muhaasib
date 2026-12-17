using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Sales.Warranties.AttachSerial;

public record AttachSerialCommand(
    Guid RegistrationId,
    string SerialNumber,
    bool ActivateWarranty = true) : IRequest<WarrantyRegistrationDto>, IRequiresPermission, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => PermissionCatalog.InventoryManage;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "warranties.attach-serial";
    public bool IdempotencyRequired { get; init; } = false;
}
