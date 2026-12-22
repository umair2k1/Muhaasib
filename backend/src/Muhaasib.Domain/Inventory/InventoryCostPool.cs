using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Inventory;

public readonly record struct PooledWacRecalculation(
    decimal PreviousAvgCost,
    decimal NewAvgCost,
    int PreviousTotalQty,
    int AddedQty,
    int NewTotalQty,
    decimal ExistingValue,
    decimal AddedTotalCost,
    decimal NewTotalValue,
    decimal RecognizedUnitCost);

public class InventoryCostPool
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid ProductId { get; private set; }
    public Guid? ProductVariantId { get; private set; }
    public int TotalQty { get; private set; }
    public decimal AverageUnitCost { get; private set; }
    public decimal LastRecognizedUnitCost { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public uint RowVersion { get; private set; }

    private InventoryCostPool() { }

    public static InventoryCostPool Create(
        Guid tenantId,
        Guid productId,
        Guid? productVariantId,
        decimal initialAverageUnitCost,
        int initialTotalQty = 0,
        DateTimeOffset? updatedAt = null)
    {
        if (initialAverageUnitCost < 0m)
            throw new DomainValidationException("invalid_cost", "Average unit cost cannot be negative.");
        if (initialTotalQty < 0)
            throw new DomainValidationException("invalid_quantity", "Total quantity cannot be negative.");

        var rounded = Money.Round2(initialAverageUnitCost);
        return new InventoryCostPool
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ProductId = productId,
            ProductVariantId = productVariantId,
            TotalQty = initialTotalQty,
            AverageUnitCost = rounded,
            LastRecognizedUnitCost = rounded,
            UpdatedAt = updatedAt ?? TimeProvider.System.GetUtcNow()
        };
    }

    public PooledWacRecalculation ApplyPurchase(
        int addedQty,
        decimal addedTotalCost,
        DateTimeOffset? updatedAt = null)
    {
        var result = ValuationCalculator.RecalculatePooledWac(
            TotalQty,
            AverageUnitCost,
            addedQty,
            addedTotalCost);

        TotalQty = result.NewTotalQty;
        AverageUnitCost = result.NewAvgCost;
        LastRecognizedUnitCost = result.RecognizedUnitCost;
        UpdatedAt = updatedAt ?? TimeProvider.System.GetUtcNow();
        return result;
    }

    public void AdjustQty(int qtyDelta, DateTimeOffset? updatedAt = null)
    {
        TotalQty = Math.Max(0, TotalQty + qtyDelta);
        UpdatedAt = updatedAt ?? TimeProvider.System.GetUtcNow();
    }

    public void SeedFromExisting(decimal averageUnitCost, DateTimeOffset? updatedAt = null)
    {
        if (averageUnitCost < 0m)
            throw new DomainValidationException("invalid_cost", "Average unit cost cannot be negative.");

        AverageUnitCost = Money.Round2(averageUnitCost);
        LastRecognizedUnitCost = AverageUnitCost;
        UpdatedAt = updatedAt ?? TimeProvider.System.GetUtcNow();
    }

    public static InventoryCostPool Rehydrate(
        Guid id,
        Guid tenantId,
        Guid productId,
        Guid? productVariantId,
        int totalQty,
        decimal averageUnitCost,
        decimal lastRecognizedUnitCost,
        DateTimeOffset updatedAt)
    {
        if (id == Guid.Empty)
            throw new DomainValidationException("invalid_cost_pool", "Cost pool ID is required.");
        if (tenantId == Guid.Empty)
            throw new DomainValidationException("invalid_tenant_id", "Tenant ID is required.");
        if (productId == Guid.Empty)
            throw new DomainValidationException("invalid_product_id", "Product ID is required.");
        if (totalQty < 0)
            throw new DomainValidationException("invalid_quantity", "Total quantity cannot be negative.");
        if (averageUnitCost < 0m || lastRecognizedUnitCost < 0m)
            throw new DomainValidationException("invalid_cost", "Cost pool unit costs cannot be negative.");

        return new InventoryCostPool
        {
            Id = id,
            TenantId = tenantId,
            ProductId = productId,
            ProductVariantId = productVariantId,
            TotalQty = totalQty,
            AverageUnitCost = Money.Round2(averageUnitCost),
            LastRecognizedUnitCost = Money.Round2(lastRecognizedUnitCost),
            UpdatedAt = updatedAt
        };
    }

    /// <summary>
    /// Applies an opening-balance stock migration entry into the pooled WAC without fabricating a purchase.
    /// Reuses <see cref="ValuationCalculator.RecalculatePooledWac"/> so multi-location opening stock blends accurately.
    /// </summary>
    public PooledWacRecalculation ApplyOpeningBalance(
        int openingQty,
        decimal openingUnitCost,
        DateTimeOffset? updatedAt = null)
    {
        if (openingQty <= 0)
            throw new DomainValidationException("invalid_quantity", "Opening stock quantity must be positive.");
        if (openingUnitCost < 0m)
            throw new DomainValidationException("invalid_cost", "Opening unit cost cannot be negative.");
        if ((long)TotalQty + openingQty > int.MaxValue)
            throw new DomainValidationException("invalid_quantity", "Combined inventory quantity exceeds maximum supported limit.");

        decimal addedTotalCost;
        try
        {
            addedTotalCost = Money.Round2(checked(openingQty * openingUnitCost));
        }
        catch (OverflowException)
        {
            throw new DomainValidationException("invalid_opening_balance_amount", "Opening stock value exceeds supported decimal range.");
        }

        return ApplyPurchase(openingQty, addedTotalCost, updatedAt);
    }
}
