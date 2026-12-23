using System.Text;
using Muhaasib.Application.OpeningBalances;

namespace Muhaasib.Application.Reporting.SupplierOutstanding;

public static class SupplierOutstandingExportWriter
{
    public static string ToCsv(SupplierOutstandingReportDto report)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Supplier,Phone,BrandOrCategory,OpeningBalance,TotalPurchases,TotalPayments,TotalReturns,TotalCredits,TotalDebits,CurrentPayable,OutstandingPayable,AdvanceCredit");

        foreach (var s in report.Suppliers)
        {
            sb.AppendLine(string.Join(",",
                Esc(s.SupplierName),
                Esc(s.Phone ?? ""),
                Esc(s.BrandOrCategory ?? ""),
                Fmt(s.OpeningBalance),
                Fmt(s.TotalPurchases),
                Fmt(s.TotalPayments),
                Fmt(s.TotalReturns),
                Fmt(s.TotalCredits),
                Fmt(s.TotalDebits),
                Fmt(s.CurrentPayable),
                Fmt(s.OutstandingPayable),
                Fmt(s.AdvanceCredit)));
        }

        sb.AppendLine(string.Join(",",
            "TOTAL",
            "",
            "",
            Fmt(report.TotalOpeningBalance),
            Fmt(report.TotalPurchases),
            Fmt(report.TotalPayments),
            Fmt(report.TotalReturns),
            Fmt(report.Suppliers.Sum(s => s.TotalCredits)),
            Fmt(report.Suppliers.Sum(s => s.TotalDebits)),
            Fmt(report.NetPayableBalance),
            Fmt(report.TotalOutstandingPayable),
            Fmt(report.TotalAdvanceCredit)));

        return sb.ToString();
    }

    public static byte[] ToXlsx(SupplierOutstandingReportDto report)
    {
        static OpeningBalanceXlsxCodec.CellSpec Txt(string? v) => OpeningBalanceXlsxCodec.CellSpec.FromText(v);
        static OpeningBalanceXlsxCodec.CellSpec Num(decimal v) => OpeningBalanceXlsxCodec.CellSpec.FromDecimal(v);
        static OpeningBalanceXlsxCodec.CellSpec Int(long v) => OpeningBalanceXlsxCodec.CellSpec.FromInt(v);

        var sheets = new List<OpeningBalanceXlsxCodec.TypedSheetSpec>
        {
            new(
                "Summary",
                new[] { "Metric", "Value" },
                new List<IReadOnlyList<OpeningBalanceXlsxCodec.CellSpec>>
                {
                    new[] { Txt("Scope"), Txt(report.BranchId.HasValue ? $"Branch {report.BranchId}" : "Consolidated (All Branches)") },
                    new[] { Txt("Total Suppliers"), Int(report.TotalSuppliers) },
                    new[] { Txt("Suppliers With Payable"), Int(report.SuppliersWithPayable) },
                    new[] { Txt("Suppliers With Advance Credit"), Int(report.SuppliersWithAdvanceCredit) },
                    new[] { Txt("Total Opening Balance"), Num(report.TotalOpeningBalance) },
                    new[] { Txt("Total Purchases"), Num(report.TotalPurchases) },
                    new[] { Txt("Total Payments"), Num(report.TotalPayments) },
                    new[] { Txt("Total Returns"), Num(report.TotalReturns) },
                    new[] { Txt("Total Outstanding Payable"), Num(report.TotalOutstandingPayable) },
                    new[] { Txt("Total Advance Credit"), Num(report.TotalAdvanceCredit) },
                    new[] { Txt("Net Payable Balance"), Num(report.NetPayableBalance) }
                }),
            new(
                "Suppliers",
                new[] { "Supplier", "Phone", "BrandOrCategory", "OpeningBalance", "TotalPurchases", "TotalPayments", "TotalReturns", "TotalCredits", "TotalDebits", "CurrentPayable", "OutstandingPayable", "AdvanceCredit" },
                report.Suppliers.Select(s => (IReadOnlyList<OpeningBalanceXlsxCodec.CellSpec>)new[]
                {
                    Txt(s.SupplierName), Txt(s.Phone ?? ""), Txt(s.BrandOrCategory ?? ""),
                    Num(s.OpeningBalance), Num(s.TotalPurchases), Num(s.TotalPayments), Num(s.TotalReturns),
                    Num(s.TotalCredits), Num(s.TotalDebits), Num(s.CurrentPayable),
                    Num(s.OutstandingPayable), Num(s.AdvanceCredit)
                }).ToList())
        };

        return OpeningBalanceXlsxCodec.WriteWorkbookTyped(sheets);
    }

    private static string Esc(string? value) => ReportAggregationHelpers.EscapeCsvText(value);
    private static string Fmt(decimal value) => ReportAggregationHelpers.FormatCsvDecimal(value);
}
