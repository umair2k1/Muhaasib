using System.Globalization;
using System.Text;
using Muhaasib.Application.OpeningBalances;

namespace Muhaasib.Application.Reporting.DiscountsAndReturns;

public static class DiscountsAndReturnsExportWriter
{
    public static string ToCsv(DiscountsAndReturnsReportDto report)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Discounts & Returns Report,{report.From:yyyy-MM-dd},{report.To:yyyy-MM-dd}");
        sb.AppendLine();

        sb.AppendLine("Branch,LineDiscounts,RegularBillDiscounts,SavingsBenefitDiscounts,TotalDiscounts,DiscountedInvoices,SalesReturnCount,SalesReturnsTotal,PurchaseReturnCount,PurchaseReturnQty,PurchaseReturnsTotal");
        sb.AppendLine(string.Join(",",
            "CONSOLIDATED",
            Fmt(report.Discounts.LineDiscountTotal),
            Fmt(report.Discounts.RegularBillDiscountTotal),
            Fmt(report.Discounts.SavingsBenefitDiscountTotal),
            Fmt(report.Discounts.TotalDiscounts),
            report.Discounts.DiscountedInvoiceCount.ToString(CultureInfo.InvariantCulture),
            report.SalesReturnCount.ToString(CultureInfo.InvariantCulture),
            Fmt(report.SalesReturnsTotal),
            report.PurchaseReturnCount.ToString(CultureInfo.InvariantCulture),
            report.PurchaseReturnQty.ToString(CultureInfo.InvariantCulture),
            Fmt(report.PurchaseReturnsTotal)));

        foreach (var b in report.ByBranch)
        {
            sb.AppendLine(string.Join(",",
                Esc(b.BranchName),
                Fmt(b.Discounts.LineDiscountTotal),
                Fmt(b.Discounts.RegularBillDiscountTotal),
                Fmt(b.Discounts.SavingsBenefitDiscountTotal),
                Fmt(b.Discounts.TotalDiscounts),
                b.Discounts.DiscountedInvoiceCount.ToString(CultureInfo.InvariantCulture),
                b.SalesReturnCount.ToString(CultureInfo.InvariantCulture),
                Fmt(b.SalesReturnsTotal),
                b.PurchaseReturnCount.ToString(CultureInfo.InvariantCulture),
                b.PurchaseReturnQty.ToString(CultureInfo.InvariantCulture),
                Fmt(b.PurchaseReturnsTotal)));
        }

        sb.AppendLine();
        sb.AppendLine("SALES_RETURNS");
        sb.AppendLine("Date,Branch,ReturnType,ReferenceId,CustomerName,Amount,Description");
        foreach (var r in report.SalesReturns)
        {
            sb.AppendLine(string.Join(",",
                r.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                Esc(r.BranchName),
                Esc(r.ReturnType),
                Esc(r.ReferenceId),
                Esc(r.CustomerName ?? ""),
                Fmt(r.Amount),
                Esc(r.Description)));
        }

        sb.AppendLine();
        sb.AppendLine("PURCHASE_RETURNS");
        sb.AppendLine("ReturnDate,Branch,ReturnNumber,SupplierName,TotalQty,TotalAmount,SettlementType,Reason");
        foreach (var pr in report.PurchaseReturns)
        {
            sb.AppendLine(string.Join(",",
                pr.ReturnDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                Esc(pr.BranchName),
                Esc(pr.ReturnNumber),
                Esc(pr.SupplierName),
                pr.TotalQty.ToString(CultureInfo.InvariantCulture),
                Fmt(pr.TotalAmount),
                Esc(pr.SettlementType),
                Esc(pr.Reason ?? "")));
        }

        return sb.ToString();
    }

    public static byte[] ToXlsx(DiscountsAndReturnsReportDto report)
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
                    new[] { Txt("Period"), Txt($"{report.From:yyyy-MM-dd} to {report.To:yyyy-MM-dd}") },
                    new[] { Txt("Line Discounts"), Num(report.Discounts.LineDiscountTotal) },
                    new[] { Txt("Regular Bill Discounts"), Num(report.Discounts.RegularBillDiscountTotal) },
                    new[] { Txt("Savings Benefit Discounts"), Num(report.Discounts.SavingsBenefitDiscountTotal) },
                    new[] { Txt("Total Discounts"), Num(report.Discounts.TotalDiscounts) },
                    new[] { Txt("Discounted Invoices"), Int(report.Discounts.DiscountedInvoiceCount) },
                    new[] { Txt("Sales Return Count"), Int(report.SalesReturnCount) },
                    new[] { Txt("Sales Returns Total"), Num(report.SalesReturnsTotal) },
                    new[] { Txt("Void Reversals Total"), Num(report.VoidReversalsTotal) },
                    new[] { Txt("Refunds Total"), Num(report.RefundsTotal) },
                    new[] { Txt("Exchange Returns Total"), Num(report.ExchangeReturnsTotal) },
                    new[] { Txt("Purchase Return Count"), Int(report.PurchaseReturnCount) },
                    new[] { Txt("Purchase Return Qty"), Num(report.PurchaseReturnQty) },
                    new[] { Txt("Purchase Returns Total"), Num(report.PurchaseReturnsTotal) }
                }),
            new(
                "By Branch",
                new[] { "Branch", "LineDiscounts", "RegularBillDiscounts", "SavingsBenefitDiscounts", "TotalDiscounts", "DiscountedInvoices", "SalesReturnCount", "SalesReturnsTotal", "PurchaseReturnCount", "PurchaseReturnQty", "PurchaseReturnsTotal" },
                report.ByBranch.Select(b => (IReadOnlyList<OpeningBalanceXlsxCodec.CellSpec>)new[]
                {
                    Txt(b.BranchName), Num(b.Discounts.LineDiscountTotal), Num(b.Discounts.RegularBillDiscountTotal),
                    Num(b.Discounts.SavingsBenefitDiscountTotal), Num(b.Discounts.TotalDiscounts),
                    Int(b.Discounts.DiscountedInvoiceCount), Int(b.SalesReturnCount), Num(b.SalesReturnsTotal),
                    Int(b.PurchaseReturnCount), Num(b.PurchaseReturnQty), Num(b.PurchaseReturnsTotal)
                }).ToList()),
            new(
                "Sales Returns",
                new[] { "Date", "Branch", "ReturnType", "ReferenceId", "CustomerName", "Amount", "Description" },
                report.SalesReturns.Select(r => (IReadOnlyList<OpeningBalanceXlsxCodec.CellSpec>)new[]
                {
                    Txt(r.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                    Txt(r.BranchName), Txt(r.ReturnType), Txt(r.ReferenceId), Txt(r.CustomerName ?? ""),
                    Num(r.Amount), Txt(r.Description)
                }).ToList()),
            new(
                "Purchase Returns",
                new[] { "ReturnDate", "Branch", "ReturnNumber", "SupplierName", "TotalQty", "TotalAmount", "SettlementType", "Reason" },
                report.PurchaseReturns.Select(pr => (IReadOnlyList<OpeningBalanceXlsxCodec.CellSpec>)new[]
                {
                    Txt(pr.ReturnDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                    Txt(pr.BranchName), Txt(pr.ReturnNumber), Txt(pr.SupplierName),
                    Num(pr.TotalQty), Num(pr.TotalAmount), Txt(pr.SettlementType), Txt(pr.Reason ?? "")
                }).ToList())
        };

        return OpeningBalanceXlsxCodec.WriteWorkbookTyped(sheets);
    }

    private static string Esc(string? value) => ReportAggregationHelpers.EscapeCsvText(value);
    private static string Fmt(decimal value) => ReportAggregationHelpers.FormatCsvDecimal(value);
}
