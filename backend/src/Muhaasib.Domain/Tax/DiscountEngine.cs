using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Tax;

public static class DiscountEngine
{
    /// <summary>
    /// Applies a proportional invoice-level discount to a line's tax components.
    /// <paramref name="subtotal"/> represents the GROSS pre-discount invoice subtotal
    /// (the sum of gross line totals, i.e., unitPrice * qty across lines), consistent with CheckoutHandler (P-510).
    /// </summary>
    public static LineTax ApplyProportionalDiscount(LineTax before, decimal subtotal, decimal discount, bool reconcileRemainder = false)
    {
        if (subtotal < 0) throw new ArgumentOutOfRangeException(nameof(subtotal), "Subtotal cannot be negative.");
        if (discount < 0)
            throw new DomainValidationException("discount_negative", "Discount cannot be negative.");
        if (discount > subtotal)
            throw new DomainValidationException("discount_exceeds_subtotal", "Discount cannot exceed subtotal.");
        if (subtotal == 0m)
        {
            // Nothing to discount proportionally against; factor is undefined -> treat as 1
            // (no-op) rather than dividing by zero, since a zero subtotal implies a zero
            // grand total regardless.
            return before;
        }
        var grand = Money.Round2(subtotal - discount);
        if (grand == 0m)
        {
            return LineTax.Zero;
        }
        var factor = (subtotal - discount) / subtotal;
        var taxable = Money.Round2(before.Taxable * factor);
        var cgst = Money.Round2(before.Cgst * factor);
        var sgst = Money.Round2(before.Sgst * factor);
        var igst = Money.Round2(before.Igst * factor);
        if (reconcileRemainder)
        {
            var remainder = Money.Round2(grand - (taxable + cgst + sgst + igst));
            if (remainder > 0m)
            {
                taxable = Money.Round2(taxable + remainder);
            }
            else if (remainder < 0m)
            {
                var toAbsorb = -remainder;
                var fromTaxable = Math.Min(taxable, toAbsorb);
                taxable = Money.Round2(taxable - fromTaxable);
                toAbsorb = Money.Round2(toAbsorb - fromTaxable);

                var fromCgst = Math.Min(cgst, toAbsorb);
                cgst = Money.Round2(cgst - fromCgst);
                toAbsorb = Money.Round2(toAbsorb - fromCgst);

                var fromSgst = Math.Min(sgst, toAbsorb);
                sgst = Money.Round2(sgst - fromSgst);
                toAbsorb = Money.Round2(toAbsorb - fromSgst);

                var fromIgst = Math.Min(igst, toAbsorb);
                igst = Money.Round2(igst - fromIgst);
            }
        }
        return new LineTax(taxable, cgst, sgst, igst);
    }
}
