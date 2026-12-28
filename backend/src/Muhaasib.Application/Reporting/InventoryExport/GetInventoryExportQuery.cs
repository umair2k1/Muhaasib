using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Purchasing;

namespace Muhaasib.Application.Reporting.InventoryExport;

public record GetInventoryExportQuery(string[]? Categories = null, Guid[]? BranchIds = null)
    : IRequest<InventoryExportDto>, IReportingRequest;

public record PhysicalInventoryExportRowDto(
    string Item,
    string Category,
    decimal Quantity,
    decimal PurchasePrice,
    decimal SellingPrice,
    decimal Gst,
    string? Hsn,
    string? Supplier,
    string? ImeiSummary);

public record InventoryExportDto(
    IReadOnlyList<PhysicalInventoryExportRowDto> PhysicalItems);

public class GetInventoryExportHandler : IRequestHandler<GetInventoryExportQuery, InventoryExportDto>
{
    private readonly IReportingDbContext _db;
    private readonly IAccessScope _scope;

    public GetInventoryExportHandler(IReportingDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<InventoryExportDto> Handle(GetInventoryExportQuery request, CancellationToken ct)
    {
        if (!_scope.IsAuthenticated)
            throw new DomainException("unauthenticated", "Authentication is required.");

        var canViewCost = await ReportAggregationHelpers.HasLiveOwnerOrPermissionAsync(
            _db, _scope.TenantId, _scope.UserId, PermissionCatalog.InventoryCostView, ct);

        var requestedCategories = request.Categories?
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c.Trim())
            .Distinct()
            .ToArray();

        var physicalRows = new List<PhysicalInventoryExportRowDto>();
        {
            var productsQuery = _db.Set<Product>().AsNoTracking();
            if (requestedCategories is { Length: > 0 })
            {
                productsQuery = productsQuery.Where(p => requestedCategories.Contains(p.Category));
            }
            var physicalProducts = await productsQuery
                .OrderBy(p => p.Name)
                .ToListAsync(ct);

            var invQuery = _db.Set<BranchInventory>().AsNoTracking();
            if (request.BranchIds != null && request.BranchIds.Length > 0)
            {
                invQuery = invQuery.Where(bi => request.BranchIds.Contains(bi.BranchId));
            }
            var invList = await invQuery.ToListAsync(ct);
            var stockByProduct = invList.GroupBy(bi => bi.ProductId).ToDictionary(g => g.Key, g => g.Sum(x => x.StockQty));

            var imeiQuery = _db.Set<InventoryImei>().AsNoTracking()
                .Where(i => i.Status == ImeiStatus.InStock);
            if (request.BranchIds != null && request.BranchIds.Length > 0)
            {
                imeiQuery = imeiQuery.Where(i => request.BranchIds.Contains(i.BranchId));
            }
            var imeis = await imeiQuery.OrderBy(i => i.Imei).ToListAsync(ct);
            var imeisByProduct = imeis.GroupBy(i => i.ProductId).ToDictionary(g => g.Key, g => g.Select(x => x.Imei).ToList());

            var purchases = await _db.Set<Purchase>().AsNoTracking()
                .OrderByDescending(pu => pu.PurchaseDate)
                .ToListAsync(ct);
            var supplierByProduct = purchases
                .Where(pu => !string.IsNullOrWhiteSpace(pu.SupplierName))
                .GroupBy(pu => pu.ProductId)
                .ToDictionary(g => g.Key, g => g.First().SupplierName);

            foreach (var p in physicalProducts)
            {
                stockByProduct.TryGetValue(p.Id, out decimal quantity);
                supplierByProduct.TryGetValue(p.Id, out string? supplier);
                imeisByProduct.TryGetValue(p.Id, out var imeiList);

                string? imeiSummary = null;
                if (imeiList != null && imeiList.Count > 0)
                {
                    imeiSummary = imeiList.Count <= 10
                        ? string.Join(", ", imeiList)
                        : $"{string.Join(", ", imeiList.Take(10))}, +{imeiList.Count - 10} more";
                }

                decimal purchasePrice = canViewCost ? p.PurchasePrice : 0m;

                physicalRows.Add(new PhysicalInventoryExportRowDto(
                    Item: p.Name,
                    Category: p.Category ?? "Uncategorized",
                    Quantity: quantity,
                    PurchasePrice: purchasePrice,
                    SellingPrice: p.SellPrice,
                    Gst: p.GstRate,
                    Hsn: p.HsnCode,
                    Supplier: supplier,
                    ImeiSummary: imeiSummary));
            }
        }

        return new InventoryExportDto(physicalRows);
    }
}
