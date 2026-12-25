using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Identity;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Tenancy.LocationTypes;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;

namespace Muhaasib.Application.Inventory.Discrepancies;

public record ResolveStockDiscrepancyCommand(
    Guid DiscrepancyId,
    string ResolutionType,
    string Notes,
    decimal? AdjustmentQty = null)
    : IRequest<PendingStockDiscrepancyDto>, IHighImpactOperation, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => PermissionCatalog.InventoryAdjustments;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"inventory.discrepancies.resolve:{DiscrepancyId}";
    public bool IdempotencyRequired => true;
}

public class ResolveStockDiscrepancyValidator : AbstractValidator<ResolveStockDiscrepancyCommand>
{
    public ResolveStockDiscrepancyValidator()
    {
        RuleFor(x => x.DiscrepancyId).NotEmpty();
        RuleFor(x => x.ResolutionType)
            .NotEmpty()
            .Must(t => StockDiscrepancyResolutionType.All.Contains(t))
            .WithMessage($"ResolutionType must be one of: {string.Join(", ", StockDiscrepancyResolutionType.All)}.");
        RuleFor(x => x.Notes)
            .NotEmpty()
            .MaximumLength(500)
            .Must(n => n is null || !n.Contains('\0'))
            .WithMessage("Notes must not contain NUL characters.");
        When(x => x.ResolutionType == StockDiscrepancyResolutionType.StockAdjustment, () =>
        {
            RuleFor(x => x.AdjustmentQty)
                .NotNull()
                .GreaterThan(0m)
                .Must(q => !q.HasValue || Muhaasib.Domain.Common.QuantityRules.HasValidScale(q.Value))
                .WithMessage($"AdjustmentQty must be positive with at most {Muhaasib.Domain.Common.QuantityRules.MaxScale} decimal places when resolving via StockAdjustment.");
        });
        When(x => x.ResolutionType == StockDiscrepancyResolutionType.DocumentedResolution, () =>
        {
            RuleFor(x => x.AdjustmentQty)
                .Null()
                .WithMessage("AdjustmentQty must be null when resolving via DocumentedResolution.");
        });
    }
}

public class ResolveStockDiscrepancyHandler
    : IRequestHandler<ResolveStockDiscrepancyCommand, PendingStockDiscrepancyDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IInventoryStockService _stockService;
    private readonly IAuditWriter _audit;
    private readonly IBusinessClock _clock;

    public ResolveStockDiscrepancyHandler(
        IAppDbContext db,
        IAccessScope scope,
        IInventoryStockService stockService,
        IAuditWriter audit,
        IBusinessClock clock)
    {
        _db = db;
        _scope = scope;
        _stockService = stockService;
        _audit = audit;
        _clock = clock;
    }

    public async Task<PendingStockDiscrepancyDto> Handle(
        ResolveStockDiscrepancyCommand request,
        CancellationToken ct)
    {
        var discrepancy = await _db.Set<PendingStockDiscrepancy>()
            .FirstOrDefaultAsync(d => d.Id == request.DiscrepancyId, ct);

        if (discrepancy is null)
            throw new DomainValidationException("discrepancy_not_found", "Pending stock discrepancy not found.");

        // Authorize against the discrepancy's branch (not just the request's active branch header).
        var access = await UserAccessLoader.LoadAsync(_db, _scope.UserId, _scope.TenantId, ct);
        if (!access.IsOwner)
        {
            var hasBranchAccess = access.AllBranches || access.BranchIds.Contains(discrepancy.BranchId);
            if (!hasBranchAccess || !access.Permissions.Contains(PermissionCatalog.InventoryAdjustments))
            {
                throw new DomainException(
                    "forbidden",
                    "You do not have permission to resolve stock discrepancies for this branch.");
            }
        }

        if (!string.Equals(discrepancy.Status, StockDiscrepancyStatus.Pending, StringComparison.Ordinal))
            throw new DomainValidationException("discrepancy_already_resolved", "This stock discrepancy has already been resolved.");

        string? adjustmentRefId = null;
        if (string.Equals(request.ResolutionType, StockDiscrepancyResolutionType.StockAdjustment, StringComparison.Ordinal))
        {
            var branchCaps = await LocationTypeResolver.LoadAuthoritativeCapabilitiesAsync(
                _db, _scope.TenantId, discrepancy.BranchId, ct);
            if (!branchCaps.Branch.IsActive)
                throw new DomainValidationException("branch_inactive", $"Location '{branchCaps.Branch.Code}' is inactive.");
            if (!branchCaps.HoldsInventory)
                throw new DomainValidationException(
                    "non_inventory_location_not_allowed",
                    $"Location '{branchCaps.Branch.Name}' ({branchCaps.Branch.LocationType}) is not configured to hold inventory.");

            adjustmentRefId = discrepancy.Id.ToString();
            await _stockService.IncreaseStockAsync(
                discrepancy.BranchId,
                discrepancy.ProductId,
                request.AdjustmentQty!.Value,
                discrepancy.UnitCost > 0m ? discrepancy.UnitCost : null,
                MovementType.Adjustment,
                "StockDiscrepancyResolution",
                adjustmentRefId,
                ct,
                discrepancy.ProductVariantId,
                applyCostOnlyIfNewRow: true);
        }

        var now = _clock.UtcNow;
        discrepancy.Resolve(
            _scope.UserId,
            now,
            request.ResolutionType,
            request.Notes,
            request.AdjustmentQty,
            adjustmentRefId);

        await _audit.WriteAsync(
            discrepancy.BranchId,
            "inventory.stock_discrepancy.resolved",
            "PendingStockDiscrepancy",
            discrepancy.Id.ToString(),
            new
            {
                discrepancy.SaleId,
                discrepancy.InvoiceNumber,
                discrepancy.ProductId,
                discrepancy.ProductVariantId,
                discrepancy.ShortageQty,
                resolutionType = request.ResolutionType,
                notes = discrepancy.ResolutionNotes,
                adjustmentQty = request.AdjustmentQty,
                adjustmentReferenceId = adjustmentRefId
            },
            ct);

        await _db.SaveChangesAsync(ct);

        var productName = await _db.Set<Product>()
            .AsNoTracking()
            .Where(p => p.Id == discrepancy.ProductId)
            .Select(p => p.Name)
            .FirstOrDefaultAsync(ct) ?? string.Empty;

        return new PendingStockDiscrepancyDto(
            discrepancy.Id,
            discrepancy.BranchId,
            discrepancy.SaleId,
            discrepancy.SaleItemId,
            discrepancy.InvoiceNumber,
            discrepancy.ProductId,
            productName,
            discrepancy.ProductVariantId,
            discrepancy.RequestedQty,
            discrepancy.AvailableQtyBeforeSale,
            discrepancy.ShortageQty,
            discrepancy.UnitCost,
            discrepancy.Status,
            discrepancy.IsOfflineSync,
            discrepancy.CreatedBy,
            discrepancy.CreatedAt,
            discrepancy.DeviceId,
            discrepancy.OperationId,
            discrepancy.ResolvedBy,
            discrepancy.ResolvedAt,
            discrepancy.ResolutionType,
            discrepancy.ResolutionNotes,
            discrepancy.AdjustmentQty,
            discrepancy.AdjustmentReferenceId);
    }
}
