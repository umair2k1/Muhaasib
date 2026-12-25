using Muhaasib.Domain.Common;

namespace Muhaasib.Domain.Inventory;

public static class ValuationCalculator
{
    public static ValuationResult Calculate(IEnumerable<StockValuationLine> lines)
    {
        decimal cost = 0m, retail = 0m;
        foreach (var line in lines)
        {
            cost += line.Qty * line.PurchasePrice;
            retail += line.Qty * line.SellPrice;
        }
        cost = Money.Round2(cost);
        retail = Money.Round2(retail);
        return new ValuationResult(cost, retail, Money.Round2(retail - cost));
    }

    public static bool IsLowStock(decimal qty, decimal threshold) => qty <= threshold;
    public static bool IsOutOfStock(decimal qty) => qty <= 0m;

    public static PooledWacRecalculation RecalculatePooledWac(
        decimal existingQty,
        decimal existingAvgCost,
        decimal addedQty,
        decimal addedTotalCost)
    {
        QuantityRules.EnsureNonNegative(existingQty, "Existing inventory quantity");
        if (existingAvgCost < 0m)
            throw new Exceptions.DomainValidationException("invalid_cost", "Existing average cost cannot be negative.");
        QuantityRules.EnsurePositive(addedQty, "Added purchase quantity");
        if (addedTotalCost < 0m)
            throw new Exceptions.DomainValidationException("invalid_landed_cost", "Added purchase cost cannot be negative.");

        var previousAvgCost = Money.Round2(existingAvgCost);
        var existingValue = Money.Round2(existingQty * previousAvgCost);
        var roundedAddedTotalCost = Money.Round2(addedTotalCost);
        var newTotalQty = QuantityRules.NormalizeScale(existingQty + addedQty);
        var newTotalValue = Money.Round2(existingValue + roundedAddedTotalCost);
        var newAvgCost = Money.Round2(newTotalValue / newTotalQty);
        var recognizedUnitCost = Money.Round2(roundedAddedTotalCost / addedQty);

        return new PooledWacRecalculation(
            PreviousAvgCost: previousAvgCost,
            NewAvgCost: newAvgCost,
            PreviousTotalQty: QuantityRules.NormalizeScale(existingQty),
            AddedQty: QuantityRules.NormalizeScale(addedQty),
            NewTotalQty: newTotalQty,
            ExistingValue: existingValue,
            AddedTotalCost: roundedAddedTotalCost,
            NewTotalValue: newTotalValue,
            RecognizedUnitCost: recognizedUnitCost);
    }
}
