using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Inventory;

public static class StockDiscrepancyStatus
{
    public const string Pending = "Pending";
    public const string Resolved = "Resolved";

    public static readonly IReadOnlyList<string> All = new[] { Pending, Resolved };
}

public static class StockDiscrepancyResolutionType
{
    public const string StockAdjustment = "StockAdjustment";
    public const string DocumentedResolution = "DocumentedResolution";

    public static readonly IReadOnlyList<string> All = new[] { StockAdjustment, DocumentedResolution };
}

public class PendingStockDiscrepancy
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid SaleId { get; private set; }
    public Guid SaleItemId { get; private set; }
    public string InvoiceNumber { get; private set; } = default!;
    public Guid ProductId { get; private set; }
    public Guid? ProductVariantId { get; private set; }
    public decimal RequestedQty { get; private set; }
    public decimal AvailableQtyBeforeSale { get; private set; }
    public decimal ShortageQty { get; private set; }
    public decimal UnitCost { get; private set; }
    public string Status { get; private set; } = StockDiscrepancyStatus.Pending;
    public bool IsOfflineSync { get; private set; }
    public Guid CreatedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }
    public Guid? ResolvedBy { get; private set; }
    public DateTimeOffset? ResolvedAt { get; private set; }
    public string? ResolutionType { get; private set; }
    public string? ResolutionNotes { get; private set; }
    public decimal? AdjustmentQty { get; private set; }
    public string? AdjustmentReferenceId { get; private set; }

    private PendingStockDiscrepancy() { }

    public static PendingStockDiscrepancy Create(
        Guid tenantId,
        Guid branchId,
        Guid saleId,
        Guid saleItemId,
        string invoiceNumber,
        Guid productId,
        Guid? productVariantId,
        decimal requestedQty,
        decimal availableQtyBeforeSale,
        decimal unitCost,
        bool isOfflineSync,
        Guid createdBy,
        DateTimeOffset createdAt,
        string? deviceId = null,
        string? operationId = null)
    {
        if (string.IsNullOrWhiteSpace(invoiceNumber))
            throw new DomainValidationException("invalid_invoice_number", "Invoice number is required.");
        QuantityRules.EnsurePositive(requestedQty, "Requested quantity");
        QuantityRules.EnsureNonNegative(availableQtyBeforeSale, "Available quantity before sale");
        if (availableQtyBeforeSale >= requestedQty)
            throw new DomainValidationException("invalid_shortage_quantity", "Shortage quantity must be positive.");
        if (unitCost < 0m)
            throw new DomainValidationException("invalid_cost", "Discrepancy unit cost cannot be negative.");

        return new PendingStockDiscrepancy
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            BranchId = branchId,
            SaleId = saleId,
            SaleItemId = saleItemId,
            InvoiceNumber = invoiceNumber.Trim(),
            ProductId = productId,
            ProductVariantId = productVariantId,
            RequestedQty = requestedQty,
            AvailableQtyBeforeSale = availableQtyBeforeSale,
            ShortageQty = QuantityRules.NormalizeScale(requestedQty - availableQtyBeforeSale),
            UnitCost = Money.Round2(unitCost),
            Status = StockDiscrepancyStatus.Pending,
            IsOfflineSync = isOfflineSync,
            CreatedBy = createdBy,
            CreatedAt = createdAt,
            DeviceId = AttributionNormalizer.Normalize(deviceId),
            OperationId = AttributionNormalizer.Normalize(operationId)
        };
    }

    public void Resolve(
        Guid resolvedBy,
        DateTimeOffset resolvedAt,
        string resolutionType,
        string notes,
        decimal? adjustmentQty = null,
        string? adjustmentReferenceId = null)
    {
        if (!string.Equals(Status, StockDiscrepancyStatus.Pending, StringComparison.Ordinal))
            throw new DomainValidationException("discrepancy_already_resolved", "This stock discrepancy has already been resolved.");
        if (string.IsNullOrWhiteSpace(resolutionType) || !StockDiscrepancyResolutionType.All.Contains(resolutionType))
            throw new DomainValidationException("invalid_discrepancy_resolution_type", $"Unknown resolution type '{resolutionType}'.");
        if (string.IsNullOrWhiteSpace(notes))
            throw new DomainValidationException("discrepancy_resolution_notes_required", "Resolution notes are required.");
        if (notes.Contains('\0'))
            throw new DomainValidationException("invalid_discrepancy_resolution_notes", "Resolution notes must not contain NUL characters.");

        if (string.Equals(resolutionType, StockDiscrepancyResolutionType.StockAdjustment, StringComparison.Ordinal))
        {
            if (adjustmentQty is null or <= 0m)
                throw new DomainValidationException("discrepancy_adjustment_qty_required", "A positive adjustment quantity is required when resolving via stock adjustment.");
            QuantityRules.EnsureValidPrecision(adjustmentQty.Value, "Adjustment quantity");
            if (string.IsNullOrWhiteSpace(adjustmentReferenceId))
                throw new DomainValidationException("discrepancy_adjustment_ref_required", "An adjustment reference ID is required when resolving via stock adjustment.");
        }
        else if (adjustmentQty is not null || !string.IsNullOrWhiteSpace(adjustmentReferenceId))
        {
            throw new DomainValidationException("invalid_discrepancy_resolution_type", "Adjustment details may only be supplied for a StockAdjustment resolution.");
        }

        Status = StockDiscrepancyStatus.Resolved;
        ResolvedBy = resolvedBy;
        ResolvedAt = resolvedAt;
        ResolutionType = resolutionType;
        ResolutionNotes = notes.Trim();
        AdjustmentQty = adjustmentQty;
        AdjustmentReferenceId = string.IsNullOrWhiteSpace(adjustmentReferenceId) ? null : adjustmentReferenceId.Trim();
    }

    public static PendingStockDiscrepancy Rehydrate(
        Guid id,
        Guid tenantId,
        Guid branchId,
        Guid saleId,
        Guid saleItemId,
        string invoiceNumber,
        Guid productId,
        Guid? productVariantId,
        decimal requestedQty,
        decimal availableQtyBeforeSale,
        decimal shortageQty,
        decimal unitCost,
        string status,
        bool isOfflineSync,
        Guid createdBy,
        DateTimeOffset createdAt,
        string? deviceId,
        string? operationId,
        Guid? resolvedBy,
        DateTimeOffset? resolvedAt,
        string? resolutionType,
        string? resolutionNotes,
        decimal? adjustmentQty,
        string? adjustmentReferenceId)
    {
        return new PendingStockDiscrepancy
        {
            Id = id,
            TenantId = tenantId,
            BranchId = branchId,
            SaleId = saleId,
            SaleItemId = saleItemId,
            InvoiceNumber = invoiceNumber,
            ProductId = productId,
            ProductVariantId = productVariantId,
            RequestedQty = requestedQty,
            AvailableQtyBeforeSale = availableQtyBeforeSale,
            ShortageQty = shortageQty,
            UnitCost = unitCost,
            Status = status,
            IsOfflineSync = isOfflineSync,
            CreatedBy = createdBy,
            CreatedAt = createdAt,
            DeviceId = deviceId,
            OperationId = operationId,
            ResolvedBy = resolvedBy,
            ResolvedAt = resolvedAt,
            ResolutionType = resolutionType,
            ResolutionNotes = resolutionNotes,
            AdjustmentQty = adjustmentQty,
            AdjustmentReferenceId = adjustmentReferenceId
        };
    }
}
