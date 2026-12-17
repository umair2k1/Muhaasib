using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Catalog.Barcodes.AddProductBarcode;

public class AddProductBarcodeHandler : IRequestHandler<AddProductBarcodeCommand, ProductBarcodeDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly TimeProvider _clock;

    public AddProductBarcodeHandler(IAppDbContext db, IAccessScope scope, TimeProvider clock)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
    }

    public async Task<ProductBarcodeDto> Handle(AddProductBarcodeCommand request, CancellationToken ct)
    {
        var variant = await _db.Set<ProductVariant>()
            .AsNoTracking()
            .FirstOrDefaultAsync(v => v.Id == request.VariantId && v.ProductId == request.ProductId && v.TenantId == _scope.TenantId, ct);

        if (variant is null)
        {
            var productExists = await _db.Set<Product>()
                .AsNoTracking()
                .AnyAsync(p => p.Id == request.ProductId && p.TenantId == _scope.TenantId, ct);

            if (!productExists)
                throw new DomainException("product_not_found", $"Product '{request.ProductId}' was not found.");

            throw new DomainException("variant_not_found", $"Variant '{request.VariantId}' was not found.");
        }

        var entity = ProductBarcode.Create(
            _scope.TenantId,
            request.ProductId,
            request.VariantId,
            request.Barcode,
            request.BarcodeType,
            request.Format,
            request.IsPrimary,
            _scope.UserId,
            _clock.GetUtcNow());

        var existsOnVariant = await _db.Set<ProductBarcode>()
            .AsNoTracking()
            .AnyAsync(b => b.TenantId == _scope.TenantId
                        && b.ProductVariantId == request.VariantId
                        && b.NormalizedBarcode == entity.NormalizedBarcode, ct);

        if (existsOnVariant)
        {
            throw new DomainException(
                "barcode_already_exists",
                $"Barcode '{entity.Barcode}' is already linked to this variant.");
        }

        var settings = await BarcodeSettingsHelper.LoadAsync(_db, _scope.TenantId, ct);
        if (!settings.AllowDuplicateBarcodeAcrossVariants)
        {
            var assignedElsewhere = await _db.Set<ProductBarcode>()
                .AsNoTracking()
                .AnyAsync(b => b.TenantId == _scope.TenantId
                            && b.NormalizedBarcode == entity.NormalizedBarcode, ct);

            if (assignedElsewhere)
            {
                throw new DomainException(
                    "barcode_already_assigned",
                    $"Barcode '{entity.Barcode}' is already assigned to another product variant.");
            }
        }

        if (request.IsPrimary)
        {
            var existingPrimaries = await _db.Set<ProductBarcode>()
                .Where(b => b.TenantId == _scope.TenantId && b.ProductVariantId == request.VariantId && b.IsPrimary)
                .ToListAsync(ct);

            foreach (var p in existingPrimaries)
                p.SetPrimary(false);
        }

        await _db.Set<ProductBarcode>().AddAsync(entity, ct);
        await _db.SaveChangesAsync(ct);

        return new ProductBarcodeDto(
            entity.Id,
            entity.ProductId,
            entity.ProductVariantId,
            entity.Barcode,
            entity.BarcodeType,
            entity.Format,
            entity.IsPrimary,
            entity.CreatedAt);
    }
}
