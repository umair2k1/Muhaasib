using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Inventory;

public readonly record struct LandedCostAllocation(
    decimal BaseCost,
    decimal Freight,
    decimal PurchaseDiscount,
    decimal NonCreditableTax,
    decimal OtherAdjustments,
    decimal TotalLandedCost,
    decimal RecognizedUnitCost);

public readonly record struct LandedCostBreakdown(
    decimal Freight = 0m,
    decimal PurchaseDiscount = 0m,
    decimal NonCreditableTax = 0m,
    decimal OtherAdjustments = 0m)
{
    public static LandedCostBreakdown Zero => new(0m, 0m, 0m, 0m);

    public LandedCostAllocation Allocate(int qty, decimal purchaseRate)
    {
        if (qty <= 0)
            throw new DomainValidationException("invalid_quantity", "Purchase quantity must be positive.");
        if (purchaseRate < 0m)
            throw new DomainValidationException("invalid_purchase_rate", "Purchase rate cannot be negative.");
        if (Freight < 0m)
            throw new DomainValidationException("invalid_freight", "Freight cannot be negative.");
        if (PurchaseDiscount < 0m)
            throw new DomainValidationException("invalid_purchase_discount", "Purchase discount cannot be negative.");
        if (NonCreditableTax < 0m)
            throw new DomainValidationException("invalid_non_creditable_tax", "Non-creditable tax cannot be negative.");

        var baseCost = Money.Round2(qty * purchaseRate);
        var freight = Money.Round2(Freight);
        var discount = Money.Round2(PurchaseDiscount);
        var nonCreditableTax = Money.Round2(NonCreditableTax);
        var other = Money.Round2(OtherAdjustments);

        var totalLandedCost = Money.Round2(baseCost + freight - discount + nonCreditableTax + other);
        if (totalLandedCost < 0m)
            throw new DomainValidationException("invalid_landed_cost", "Total landed purchase cost cannot be negative.");

        var recognizedUnitCost = Money.Round2(totalLandedCost / qty);

        return new LandedCostAllocation(
            BaseCost: baseCost,
            Freight: freight,
            PurchaseDiscount: discount,
            NonCreditableTax: nonCreditableTax,
            OtherAdjustments: other,
            TotalLandedCost: totalLandedCost,
            RecognizedUnitCost: recognizedUnitCost);
    }
}
