using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Catalog.Barcodes.GenerateInternalBarcode;

public class GenerateInternalBarcodeHandler : IRequestHandler<GenerateInternalBarcodeCommand, ProductBarcodeDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly TimeProvider _clock;

    public GenerateInternalBarcodeHandler(IAppDbContext db, IAccessScope scope, TimeProvider clock)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
    }

    public async Task<ProductBarcodeDto> Handle(GenerateInternalBarcodeCommand request, CancellationToken ct)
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

        var settings = await BarcodeSettingsHelper.LoadAsync(_db, _scope.TenantId, ct);
        var format = BarcodeFormats.Normalize(request.Format, settings.InternalBarcodeFormat);
        if (format != BarcodeFormats.Code128 && format != BarcodeFormats.Ean13)
        {
            throw new DomainValidationException(
                "invalid_barcode_format",
                $"Internal barcode generation supports only '{BarcodeFormats.Code128}' and '{BarcodeFormats.Ean13}'.");
        }

        string generatedCode = string.Empty;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var candidate = format == BarcodeFormats.Ean13
                ? InternalBarcodeGenerator.GenerateEan13()
                : InternalBarcodeGenerator.GenerateCode128(settings.InternalBarcodePrefix);

            var normalized = ProductBarcode.Normalize(candidate);
            var exists = await _db.Set<ProductBarcode>()
                .AsNoTracking()
                .AnyAsync(b => b.TenantId == _scope.TenantId && b.NormalizedBarcode == normalized, ct);

            if (!exists)
            {
                generatedCode = candidate;
                break;
            }
        }

        if (string.IsNullOrEmpty(generatedCode))
        {
            throw new DomainException(
                "barcode_generation_failed",
                "Could not generate a unique internal barcode after multiple attempts.");
        }

        if (request.IsPrimary)
        {
            var existingPrimaries = await _db.Set<ProductBarcode>()
                .Where(b => b.TenantId == _scope.TenantId && b.ProductVariantId == request.VariantId && b.IsPrimary)
                .ToListAsync(ct);

            foreach (var p in existingPrimaries)
                p.SetPrimary(false);
        }

        var entity = ProductBarcode.Create(
            _scope.TenantId,
            request.ProductId,
            request.VariantId,
            generatedCode,
            BarcodeTypes.Internal,
            format,
            request.IsPrimary,
            _scope.UserId,
            _clock.GetUtcNow());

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
