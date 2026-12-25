using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Tenancy.LocationTypes;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;

namespace Muhaasib.Application.Inventory.StockCounts;

public class CreateStockCountHandler : IRequestHandler<CreateStockCountCommand, StockCountSessionDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IInventoryStockService _stockService;
    private readonly IAuditWriter _audit;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public CreateStockCountHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBranchContext branchContext,
        IInventoryStockService stockService,
        IAuditWriter audit,
        IBusinessClock clock,
        IClientRequestContext? clientContext = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
        _stockService = stockService;
        _audit = audit;
        _clock = clock;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public async Task<StockCountSessionDto> Handle(CreateStockCountCommand request, CancellationToken ct)
    {
        var branchId = _branchContext.CurrentBranchId!.Value;
        var branchCaps = await LocationTypeResolver.LoadAuthoritativeCapabilitiesAsync(_db, _scope.TenantId, branchId, ct);
        if (!branchCaps.Branch.IsActive)
            throw new DomainValidationException("branch_inactive", $"Location '{branchCaps.Branch.Code}' is inactive.");
        if (!branchCaps.HoldsInventory)
            throw new DomainValidationException(
                "non_inventory_location_not_allowed",
                $"Location '{branchCaps.Branch.Name}' ({branchCaps.Branch.LocationType}) is not configured to hold inventory.");

        var now = _clock.UtcNow;
        var countNumber = $"CNT-{now:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";

        var session = StockCountSession.Create(
            _scope.TenantId,
            branchId,
            countNumber,
            _scope.UserId,
            now,
            request.Notes,
            RequestAttribution.ResolveDeviceId(_scope, _clientContext),
            RequestAttribution.ResolveOperationId(_operationContext, _clientContext));

        var branchItems = await _db.Set<BranchInventory>()
            .AsNoTracking()
            .Where(bi => bi.TenantId == _scope.TenantId && bi.BranchId == branchId)
            .ToListAsync(ct);

        var branchItemLookup = branchItems.ToDictionary(bi => (bi.ProductId, bi.ProductVariantId));

        if (request.Lines is { Count: > 0 })
        {
            var requestedProductIds = request.Lines.Select(l => l.ProductId).Distinct().ToList();
            var existingProducts = await _db.Set<Product>()
                .AsNoTracking()
                .Where(p => p.TenantId == _scope.TenantId && requestedProductIds.Contains(p.Id))
                .Select(p => p.Id)
                .ToListAsync(ct);
            var validProductSet = existingProducts.ToHashSet();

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

                var systemQty = branchItemLookup.TryGetValue((input.ProductId, input.ProductVariantId), out var bi)
                    ? bi.StockQty
                    : 0m;
                var convertedCount = await UomResolutionHelper.ConvertToBaseAsync(
                    _db, _scope.TenantId, input.ProductId, input.ProductVariantId,
                    input.CountedQty, input.Unit, allowZero: true, fieldName: "Counted quantity", ct: ct);
                var unitCost = await _stockService.GetPooledAverageCostAsync(input.ProductId, input.ProductVariantId, ct, branchId);
                session.AddOrUpdateLine(input.ProductId, input.ProductVariantId, systemQty, convertedCount.BaseQty, unitCost, input.Notes);
            }
        }
        else if (request.SnapshotAllBranchItems)
        {
            foreach (var bi in branchItems)
            {
                var unitCost = await _stockService.GetPooledAverageCostAsync(bi.ProductId, bi.ProductVariantId, ct, branchId);
                session.AddOrUpdateLine(bi.ProductId, bi.ProductVariantId, bi.StockQty, bi.StockQty, unitCost, null);
            }
        }

        await _db.Set<StockCountSession>().AddAsync(session, ct);

        await _audit.WriteAsync(
            branchId,
            "inventory.stock_count_created",
            "StockCountSession",
            session.Id.ToString(),
            new { session.CountNumber, LineCount = session.Lines.Count, session.Notes },
            ct);

        await _db.SaveChangesAsync(ct);

        return await StockCountLoader.BuildSessionDtoAsync(_db, _scope.TenantId, session, ct);
    }
}
