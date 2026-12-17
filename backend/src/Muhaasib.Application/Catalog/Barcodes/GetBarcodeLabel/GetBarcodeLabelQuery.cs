using System.Text.Json;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Catalog.Barcodes.GetBarcodeLabel;

public record GetBarcodeLabelQuery(Guid ProductId, Guid VariantId, Guid BarcodeId, int Quantity = 1)
    : IRequest<byte[]>, IReadOnlyRequest;

public class GetBarcodeLabelHandler : IRequestHandler<GetBarcodeLabelQuery, byte[]>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBarcodeLabelPdfRenderer _renderer;

    public GetBarcodeLabelHandler(IAppDbContext db, IAccessScope scope, IBarcodeLabelPdfRenderer renderer)
    {
        _db = db;
        _scope = scope;
        _renderer = renderer;
    }

    public async Task<byte[]> Handle(GetBarcodeLabelQuery request, CancellationToken ct)
    {
        var qty = Math.Clamp(request.Quantity, 1, 100);

        var row = await (
            from b in _db.Set<ProductBarcode>().AsNoTracking()
            join v in _db.Set<ProductVariant>().AsNoTracking() on b.ProductVariantId equals v.Id
            join p in _db.Set<Product>().AsNoTracking() on b.ProductId equals p.Id
            where b.Id == request.BarcodeId
                  && b.ProductId == request.ProductId
                  && b.ProductVariantId == request.VariantId
                  && b.TenantId == _scope.TenantId
            select new
            {
                ProductName = p.Name,
                VariantName = v.Name,
                v.Sku,
                v.SellPrice,
                b.Barcode,
                b.Format
            }).FirstOrDefaultAsync(ct);

        if (row is null)
            throw new DomainException("barcode_not_found", $"Barcode '{request.BarcodeId}' was not found.");

        var shopName = await ResolveShopNameAsync(ct);

        var dto = new BarcodeLabelPdfDto(
            shopName,
            row.ProductName,
            row.VariantName,
            row.Sku,
            row.SellPrice,
            row.Barcode,
            row.Format,
            qty);

        return _renderer.Render(dto);
    }

    private async Task<string> ResolveShopNameAsync(CancellationToken ct)
    {
        var profileJson = await _db.Set<Setting>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(s => s.TenantId == _scope.TenantId && s.BranchId == null && s.Key == "shop_profile")
            .Select(s => s.ValueJson)
            .FirstOrDefaultAsync(ct);

        if (!string.IsNullOrWhiteSpace(profileJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(profileJson);
                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty("shopName", out var prop) &&
                    prop.ValueKind == JsonValueKind.String &&
                    !string.IsNullOrWhiteSpace(prop.GetString()))
                {
                    return prop.GetString()!.Trim();
                }
            }
            catch (JsonException)
            {
                // Fallback to Tenant name
            }
        }

        return await _db.Set<Tenant>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => t.Id == _scope.TenantId)
            .Select(t => t.Name)
            .FirstOrDefaultAsync(ct) ?? "Muhaasib";
    }
}
