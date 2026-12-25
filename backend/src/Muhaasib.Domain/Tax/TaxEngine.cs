using Muhaasib.Domain.Common;

namespace Muhaasib.Domain.Tax;

public static class TaxEngine
{
    public static LineTax StandardGst(decimal lineTotal, decimal gstRate)
        => StandardGst(lineTotal, gstRate, isInterState: false);

    public static LineTax StandardGst(decimal lineTotal, decimal gstRate, bool isInterState)
    {
        if (lineTotal < 0) throw new ArgumentOutOfRangeException(nameof(lineTotal), "Line total cannot be negative.");
        if (gstRate < 0) throw new ArgumentOutOfRangeException(nameof(gstRate), "GST rate cannot be negative.");
        var roundedTotal = Money.Round2(lineTotal);
        if (gstRate == 0m)
        {
            return new LineTax(roundedTotal, 0m, 0m, 0m);
        }

        var taxable = Money.Round2(lineTotal / (1 + gstRate / 100m));
        var totalGst = Money.Round2(lineTotal - taxable);
        if (isInterState)
        {
            return new LineTax(taxable, 0m, 0m, totalGst);
        }

        var cgst = Money.Round2(totalGst / 2m);
        var sgst = Money.Round2(totalGst - cgst);
        return new LineTax(taxable, cgst, sgst, 0m);
    }

    public static LineTax Exempt(decimal lineTotal)
    {
        if (lineTotal < 0) throw new ArgumentOutOfRangeException(nameof(lineTotal), "Line total cannot be negative.");
        return new LineTax(Money.Round2(lineTotal), 0m, 0m, 0m);
    }
}
