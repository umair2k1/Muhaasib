using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Catalog.Products.GetProductById;

public class GetProductByIdHandler : IRequestHandler<GetProductByIdQuery, ProductDto>
{
    private readonly IAppDbContext _db;

    public GetProductByIdHandler(IAppDbContext db)
    {
        _db = db;
    }

    public async Task<ProductDto> Handle(GetProductByIdQuery request, CancellationToken ct)
    {
        var dto = await _db.Set<Product>()
            .AsNoTracking()
            .Where(p => p.Id == request.Id)
            .Select(p => new ProductDto(
                p.Id,
                p.Name,
                p.Category,
                p.SellPrice,
                p.PurchasePrice,
                p.GstRate,
                p.IsTaxable,
                p.HsnCode,
                p.Description,
                p.IsActive,
                p.CategoryId,
                p.AttributeValues,
                p.Variants
                    .OrderByDescending(v => v.IsDefault)
                    .ThenBy(v => v.Name)
                    .Select(v => new ProductVariantDto(
                        v.Id,
                        v.ProductId,
                        v.Sku,
                        v.Name,
                        v.SellPrice,
                        v.PurchasePrice,
                        v.AttributeValues,
                        v.IsDefault,
                        v.IsActive,
                        v.WholesalePrice,
                        v.MinimumSellingPrice,
                        v.SavingsSpecialPrice,
                        v.UnitOfMeasure,
                        v.AllowDecimalQty,
                        v.SecondaryUnitOfMeasure,
                        v.SecondaryToBaseFactor,
                        v.Mrp,
                        v.ExchangePrice))
                    .ToList(),
                p.WholesalePrice,
                p.MinimumSellingPrice,
                p.IsSerialized,
                p.WarrantyMonths,
                p.RequiresSerialForWarranty,
                p.SavingsSpecialPrice,
                p.UnitOfMeasure,
                p.AllowDecimalQty,
                p.SecondaryUnitOfMeasure,
                p.SecondaryToBaseFactor,
                p.Mrp,
                p.ExchangePrice))
            .FirstOrDefaultAsync(ct);

        if (dto == null)
        {
            throw new DomainException("product_not_found", $"Product '{request.Id}' was not found.");
        }

        return dto;
    }
}
