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
        var variantExists = await _db.Set<ProductVariant>()
            .AsNoTracking()
            .AnyAsync(v => v.Id == request.VariantId && v.ProductId == request.ProductId && v.TenantId == _scope.TenantId, ct);

        if (!variantExists)
            throw new DomainException("variant_not_found", $"Variant '{request.VariantId}' was not found.");

        return await _db.Set<ProductBarcode>()
            .AsNoTracking()
            .Where(b => b.TenantId == _scope.TenantId && b.ProductId == request.ProductId && b.ProductVariantId == request.VariantId)
            .OrderByDescending(b => b.IsPrimary)
            .ThenBy(b => b.CreatedAt)
            .Select(b => new ProductBarcodeDto(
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
                null))
            .ToListAsync(ct);
    }
}
