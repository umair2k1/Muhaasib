using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;

namespace Muhaasib.Application.Catalog.Barcodes.GetAllBarcodes;

public record GetAllBarcodesQuery() : IRequest<IReadOnlyList<ProductBarcodeDto>>, IReadOnlyRequest;

public class GetAllBarcodesHandler : IRequestHandler<GetAllBarcodesQuery, IReadOnlyList<ProductBarcodeDto>>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public GetAllBarcodesHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<IReadOnlyList<ProductBarcodeDto>> Handle(GetAllBarcodesQuery request, CancellationToken ct)
    {
        return await _db.Set<ProductBarcode>()
            .AsNoTracking()
            .Where(b => b.TenantId == _scope.TenantId)
            .OrderByDescending(b => b.IsPrimary)
            .ThenBy(b => b.Barcode)
            .Select(b => new ProductBarcodeDto(
                b.Id,
                b.ProductId,
                b.ProductVariantId,
                b.Barcode,
                b.BarcodeType,
                b.Format,
                b.IsPrimary,
                b.CreatedAt))
            .ToListAsync(ct);
    }
}
