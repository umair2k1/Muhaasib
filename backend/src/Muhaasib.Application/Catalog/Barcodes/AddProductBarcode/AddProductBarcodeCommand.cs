using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Catalog.Barcodes.AddProductBarcode;

public record AddProductBarcodeCommand(
    Guid ProductId,
    Guid VariantId,
    string Barcode,
    string BarcodeType = BarcodeTypes.Manufacturer,
    string? Format = null,
    bool IsPrimary = false) : IRequest<ProductBarcodeDto>, IRequiresPermission, ISerializableRequest
{
    public string RequiredPermission => PermissionCatalog.InventoryManage;
}
