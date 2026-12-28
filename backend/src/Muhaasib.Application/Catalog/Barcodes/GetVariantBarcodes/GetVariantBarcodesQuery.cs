using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Catalog.Barcodes.GetVariantBarcodes;

public record GetVariantBarcodesQuery(Guid ProductId, Guid VariantId)
    : IRequest<IReadOnlyList<ProductBarcodeDto>>, IReadOnlyRequest;

public class GetVariantBarcodesHandler : IRequestHandler<GetVariantBarcodesQuery, IReadOnlyList<ProductBarcodeDto>>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public GetVariantBarcodesHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<IReadOnlyList<ProductBarcodeDto>> Handle(GetVariantBarcodesQuery request, CancellationToken ct)
    {
        var variantRow = await (
            from v in _db.Set<ProductVariant>().AsNoTracking()
            join p in _db.Set<Product>().AsNoTracking() on v.ProductId equals p.Id
            where v.Id == request.VariantId
                  && v.ProductId == request.ProductId
                  && v.TenantId == _scope.TenantId
                  && p.TenantId == _scope.TenantId
            select new { Product = p, Variant = v })
            .FirstOrDefaultAsync(ct);

        if (variantRow is null)
            throw new DomainException("variant_not_found", $"Variant '{request.VariantId}' was not found.");

        var uom = variantRow.Product.ResolveEffectiveUom(variantRow.Variant);
        var barcodes = await _db.Set<ProductBarcode>()
            .AsNoTracking()
            .Where(b => b.TenantId == _scope.TenantId && b.ProductId == request.ProductId && b.ProductVariantId == request.VariantId)
            .OrderByDescending(b => b.IsPrimary)
            .ThenBy(b => b.CreatedAt)
            .ToListAsync(ct);

        return barcodes.Select(b => new ProductBarcodeDto(
            b.Id,
            b.ProductId,
            b.ProductVariantId,
            b.Barcode,
            b.BarcodeType,
            b.Format,
            b.IsPrimary,
            b.CreatedAt,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            uom.BaseUnit,
            uom.AllowDecimalQty,
            uom.SecondaryUnit,
            uom.SecondaryToBaseFactor)).ToList();
    }
}
