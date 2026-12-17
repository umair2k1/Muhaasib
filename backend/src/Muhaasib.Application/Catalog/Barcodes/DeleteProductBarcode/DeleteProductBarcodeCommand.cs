using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Catalog.Barcodes.DeleteProductBarcode;

public record DeleteProductBarcodeCommand(Guid ProductId, Guid VariantId, Guid BarcodeId)
    : IRequest<Unit>, IRequiresPermission
{
    public string RequiredPermission => PermissionCatalog.InventoryManage;
}

public class DeleteProductBarcodeHandler : IRequestHandler<DeleteProductBarcodeCommand, Unit>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public DeleteProductBarcodeHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<Unit> Handle(DeleteProductBarcodeCommand request, CancellationToken ct)
    {
        var barcode = await _db.Set<ProductBarcode>()
            .FirstOrDefaultAsync(
                b => b.Id == request.BarcodeId
                     && b.ProductId == request.ProductId
                     && b.ProductVariantId == request.VariantId
                     && b.TenantId == _scope.TenantId,
                ct);

        if (barcode is null)
            throw new DomainException("barcode_not_found", $"Barcode '{request.BarcodeId}' was not found.");

        _db.Set<ProductBarcode>().Remove(barcode);
        await _db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}
