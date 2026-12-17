using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Catalog.Barcodes.GenerateInternalBarcode;

public record GenerateInternalBarcodeCommand(
    Guid ProductId,
    Guid VariantId,
    string? Format = null,
    bool IsPrimary = false) : IRequest<ProductBarcodeDto>, IRequiresPermission, ISerializableRequest
{
    public string RequiredPermission => PermissionCatalog.InventoryManage;
}
