using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Inventory;

public static class StockCountStatus
{
    public const string Draft = "Draft";
    public const string Reconciled = "Reconciled";
    public const string Cancelled = "Cancelled";

    public static readonly IReadOnlyList<string> All = new[] { Draft, Reconciled, Cancelled };
}

public class StockCountSession
{
    private readonly List<StockCountLine> _lines = new();

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid BranchId { get; private set; }
    public string CountNumber { get; private set; } = default!;
    public string Status { get; private set; } = default!;
    public string? Notes { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid CreatedBy { get; private set; }
    public DateTimeOffset? ReconciledAt { get; private set; }
    public Guid? ReconciledBy { get; private set; }
    public DateTimeOffset? CancelledAt { get; private set; }
    public Guid? CancelledBy { get; private set; }
    public string? CancelReason { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }

    public IReadOnlyList<StockCountLine> Lines => _lines;

    private StockCountSession() { }

    public static StockCountSession Create(
        Guid tenantId,
        Guid branchId,
        string countNumber,
        Guid createdBy,
        DateTimeOffset createdAt,
        string? notes = null,
        string? deviceId = null,
        string? operationId = null)
    {
        if (tenantId == Guid.Empty)
            throw new DomainValidationException("invalid_tenant", "Tenant ID is required.");
        if (branchId == Guid.Empty)
            throw new DomainValidationException("invalid_branch", "Branch ID is required.");
        if (string.IsNullOrWhiteSpace(countNumber))
            throw new DomainValidationException("invalid_count_number", "Stock count number is required.");

        return new StockCountSession
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            BranchId = branchId,
            CountNumber = countNumber.Trim(),
            Status = StockCountStatus.Draft,
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
            CreatedAt = createdAt,
            CreatedBy = createdBy,
            DeviceId = AttributionNormalizer.Normalize(deviceId),
            OperationId = AttributionNormalizer.Normalize(operationId)
        };
    }

    public static StockCountSession Rehydrate(
        Guid id,
        Guid tenantId,
        Guid branchId,
        string countNumber,
        string status,
        string? notes,
        DateTimeOffset createdAt,
        Guid createdBy,
        DateTimeOffset? reconciledAt,
        Guid? reconciledBy,
        DateTimeOffset? cancelledAt,
        Guid? cancelledBy,
        string? cancelReason,
        string? deviceId = null,
        string? operationId = null)
    {
        return new StockCountSession
        {
            Id = id,
            TenantId = tenantId,
            BranchId = branchId,
            CountNumber = countNumber,
            Status = status,
            Notes = notes,
            CreatedAt = createdAt,
            CreatedBy = createdBy,
            ReconciledAt = reconciledAt,
            ReconciledBy = reconciledBy,
            CancelledAt = cancelledAt,
            CancelledBy = cancelledBy,
            CancelReason = cancelReason,
            DeviceId = AttributionNormalizer.Normalize(deviceId),
            OperationId = AttributionNormalizer.Normalize(operationId)
        };
    }

    public StockCountLine AddOrUpdateLine(
        Guid productId,
        Guid? productVariantId,
        decimal systemQty,
        decimal countedQty,
        decimal unitCost,
        string? notes = null)
    {
        EnsureDraft();

        var existing = _lines.FirstOrDefault(l =>
            l.ProductId == productId && l.ProductVariantId == productVariantId);

        if (existing is not null)
        {
            existing.UpdateCount(countedQty, notes);
            return existing;
        }

        var line = StockCountLine.Create(
            TenantId,
            Id,
            productId,
            productVariantId,
            systemQty,
            countedQty,
            unitCost,
            notes);
        _lines.Add(line);
        return line;
    }

    public void Reconcile(Guid reconciledBy, DateTimeOffset reconciledAt)
    {
        EnsureDraft();
        if (_lines.Count == 0)
            throw new DomainValidationException("stock_count_empty", "Cannot reconcile a stock count session with no lines.");

        Status = StockCountStatus.Reconciled;
        ReconciledBy = reconciledBy;
        ReconciledAt = reconciledAt;
    }

    public void Cancel(Guid cancelledBy, DateTimeOffset cancelledAt, string reason)
    {
        EnsureDraft();
        if (string.IsNullOrWhiteSpace(reason))
            throw new DomainValidationException("invalid_cancel_reason", "Cancellation reason is required.");

        Status = StockCountStatus.Cancelled;
        CancelledBy = cancelledBy;
        CancelledAt = cancelledAt;
        CancelReason = reason.Trim();
    }

    private void EnsureDraft()
    {
        if (Status != StockCountStatus.Draft)
            throw new DomainValidationException(
                "stock_count_not_draft",
                $"Stock count session '{CountNumber}' is '{Status}' and can no longer be modified.");
    }
}

public class StockCountLine
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid SessionId { get; private set; }
    public Guid ProductId { get; private set; }
    public Guid? ProductVariantId { get; private set; }
    public decimal SystemQty { get; private set; }
    public decimal CountedQty { get; private set; }
    public decimal UnitCost { get; private set; }
    public string? Notes { get; private set; }

    public decimal VarianceQty => QuantityRules.NormalizeScale(CountedQty - SystemQty);
    public decimal VarianceValue => Money.Round2(VarianceQty * UnitCost);

    private StockCountLine() { }

    public static StockCountLine Create(
        Guid tenantId,
        Guid sessionId,
        Guid productId,
        Guid? productVariantId,
        decimal systemQty,
        decimal countedQty,
        decimal unitCost,
        string? notes = null)
    {
        if (productId == Guid.Empty)
            throw new DomainValidationException("invalid_product", "Product ID is required.");
        QuantityRules.EnsureNonNegative(systemQty, "System quantity", "invalid_system_qty");
        QuantityRules.EnsureNonNegative(countedQty, "Counted quantity", "invalid_counted_qty");
        if (unitCost < 0m)
            throw new DomainValidationException("invalid_unit_cost", "Unit cost cannot be negative.");

        return new StockCountLine
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            SessionId = sessionId,
            ProductId = productId,
            ProductVariantId = productVariantId,
            SystemQty = QuantityRules.NormalizeScale(systemQty),
            CountedQty = QuantityRules.NormalizeScale(countedQty),
            UnitCost = Money.Round2(unitCost),
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim()
        };
    }

    public static StockCountLine Rehydrate(
        Guid id,
        Guid tenantId,
        Guid sessionId,
        Guid productId,
        Guid? productVariantId,
        decimal systemQty,
        decimal countedQty,
        decimal unitCost,
        string? notes)
    {
        return new StockCountLine
        {
            Id = id,
            TenantId = tenantId,
            SessionId = sessionId,
            ProductId = productId,
            ProductVariantId = productVariantId,
            SystemQty = systemQty,
            CountedQty = countedQty,
            UnitCost = Money.Round2(unitCost),
            Notes = notes
        };
    }

    public void UpdateCount(decimal countedQty, string? notes = null)
    {
        QuantityRules.EnsureNonNegative(countedQty, "Counted quantity", "invalid_counted_qty");

        CountedQty = QuantityRules.NormalizeScale(countedQty);
        if (notes is not null)
        {
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        }
    }
}
