namespace Muhaasib.Domain.Tax;

public readonly record struct LineTax(decimal Taxable, decimal Cgst, decimal Sgst, decimal Igst = 0m)
{
    public decimal TotalGst => Cgst + Sgst + Igst;
    public static LineTax Zero => new(0m, 0m, 0m, 0m);
}
