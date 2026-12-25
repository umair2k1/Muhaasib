using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;

namespace Muhaasib.Application.Inventory.StockCounts;

public class UpsertStockCountLinesHandler : IRequestHandler<UpsertStockCountLinesCommand, StockCountSessionDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IInventoryStockService _stockService;
    private readonly IAuditWriter _audit;

    public UpsertStockCountLinesHandler(
        IAppDbContext db,
        IAccessScope scope,
        IInventoryStockService stockService,
        IAuditWriter audit)
    {
        _db = db;
        _scope = scope;
        _stockService = stockService;
        _audit = audit;
    }

    public async Task<StockCountSessionDto> Handle(UpsertStockCountLinesCommand request, CancellationToken ct)
    {
        var session = await _db.Set<StockCountSession>()
            .Include(s => s.Lines)
            .FirstOrDefaultAsync(s => s.TenantId == _scope.TenantId && s.Id == request.SessionId, ct)
            ?? throw new DomainValidationException("stock_count_not_found", "Stock count session not found.");

        if (session.Status != StockCountStatus.Draft)
            throw new DomainValidationException(
                "stock_count_not_draft",
                $"Stock count session '{session.CountNumber}' is '{session.Status}' and can no longer be modified.");

        var requestedProductIds = request.Lines.Select(l => l.ProductId).Distinct().ToList();
        var validProductSet = (await _db.Set<Product>()
            .AsNoTracking()
            .Where(p => p.TenantId == _scope.TenantId && requestedProductIds.Contains(p.Id))
            .Select(p => p.Id)
            .ToListAsync(ct)).ToHashSet();

        var requestedVariantIds = request.Lines
            .Where(l => l.ProductVariantId.HasValue)
            .Select(l => l.ProductVariantId!.Value)
            .Distinct()
            .ToList();
        var validVariants = requestedVariantIds.Count == 0
            ? new Dictionary<Guid, Guid>()
            : await _db.Set<ProductVariant>()
                .AsNoTracking()
                .Where(v => v.TenantId == _scope.TenantId && requestedVariantIds.Contains(v.Id))
                .ToDictionaryAsync(v => v.Id, v => v.ProductId, ct);

        var branchItems = await _db.Set<BranchInventory>()
            .AsNoTracking()
            .Where(bi => bi.TenantId == _scope.TenantId && bi.BranchId == session.BranchId
                && requestedProductIds.Contains(bi.ProductId))
            .ToListAsync(ct);
        var branchItemLookup = branchItems.ToDictionary(bi => (bi.ProductId, bi.ProductVariantId));

        foreach (var input in request.Lines)
        {
            if (!validProductSet.Contains(input.ProductId))
                throw new DomainValidationException("product_not_found", $"Product '{input.ProductId}' not found.");

            if (input.ProductVariantId.HasValue
                && (!validVariants.TryGetValue(input.ProductVariantId.Value, out var ownerProductId) || ownerProductId != input.ProductId))
            {
                throw new DomainValidationException("variant_not_found",
                    $"Variant '{input.ProductVariantId.Value}' not found for product '{input.ProductId}'.");
            }

            var existingLine = session.Lines.FirstOrDefault(l =>
                l.ProductId == input.ProductId && l.ProductVariantId == input.ProductVariantId);
            var convertedCount = await UomResolutionHelper.ConvertToBaseAsync(
                _db, _scope.TenantId, input.ProductId, input.ProductVariantId,
                input.CountedQty, input.Unit, allowZero: true, fieldName: "Counted quantity", ct: ct);

            if (existingLine is not null)
            {
                session.AddOrUpdateLine(input.ProductId, input.ProductVariantId, existingLine.SystemQty, convertedCount.BaseQty, existingLine.UnitCost, input.Notes);
            }
            else
            {
                var systemQty = branchItemLookup.TryGetValue((input.ProductId, input.ProductVariantId), out var bi)
                    ? bi.StockQty
                    : 0m;
                var unitCost = await _stockService.GetPooledAverageCostAsync(input.ProductId, input.ProductVariantId, ct, session.BranchId);
                session.AddOrUpdateLine(input.ProductId, input.ProductVariantId, systemQty, convertedCount.BaseQty, unitCost, input.Notes);
            }
        }

        await _audit.WriteAsync(
            session.BranchId,
            "inventory.stock_count_updated",
            "StockCountSession",
            session.Id.ToString(),
            new { session.CountNumber, UpdatedLineCount = request.Lines.Count },
            ct);

        await _db.SaveChangesAsync(ct);

        return await StockCountLoader.BuildSessionDtoAsync(_db, _scope.TenantId, session, ct);
    }
}
