using System.Globalization;
using System.Text;
using Muhaasib.Application.OpeningBalances;

namespace Muhaasib.Application.Reporting.DateRangeSales;

public static class DateRangeSalesExportWriter
{
    public static string ToCsv(DateRangeSalesReportDto report)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Date-Range Sales Report,{report.From:yyyy-MM-dd},{report.To:yyyy-MM-dd}");
        if (!string.IsNullOrWhiteSpace(report.CategoryFilter))
            sb.AppendLine($"Category Filter,{Esc(report.CategoryFilter)}");
        if (report.ProductIdFilter.HasValue)
            sb.AppendLine($"Product Filter,{report.ProductIdFilter.Value}");
        sb.AppendLine();

        sb.AppendLine("Section,Label,Revenue,BuyingCost,Profit,GstCollected,InvoiceCount,ItemsSold,Cash,Upi,DebitCard,CreditCard,Other,CollectedAmount,OutstandingAmount,SavingsDepositsCollected");
        sb.AppendLine(string.Join(",",
            "SUMMARY",
            "Consolidated",
            Fmt(report.Sales.Revenue),
            Fmt(report.Sales.BuyingCost),
            Fmt(report.Sales.Profit),
            Fmt(report.Sales.GstCollected),
            report.Sales.InvoiceCount.ToString(CultureInfo.InvariantCulture),
            report.Sales.ItemsSold.ToString(CultureInfo.InvariantCulture),
            Fmt(report.Payments.Cash),
            Fmt(report.Payments.Upi),
            Fmt(report.Payments.DebitCard),
            Fmt(report.Payments.CreditCard),
            Fmt(report.Payments.Other),
            Fmt(report.CollectedAmount),
            Fmt(report.OutstandingAmount),
            Fmt(report.SavingsDepositsCollected)));

        foreach (var b in report.ByBranch)
        {
            sb.AppendLine(string.Join(",",
                "BY_BRANCH",
                Esc(b.BranchName),
                Fmt(b.Sales.Revenue),
                Fmt(b.Sales.BuyingCost),
                Fmt(b.Sales.Profit),
                Fmt(b.Sales.GstCollected),
                b.Sales.InvoiceCount.ToString(CultureInfo.InvariantCulture),
                b.Sales.ItemsSold.ToString(CultureInfo.InvariantCulture),
                Fmt(b.Payments.Cash),
                Fmt(b.Payments.Upi),
                Fmt(b.Payments.DebitCard),
                Fmt(b.Payments.CreditCard),
                Fmt(b.Payments.Other),
                Fmt(b.CollectedAmount),
                Fmt(b.OutstandingAmount),
                Fmt(b.SavingsDepositsCollected)));
        }

        sb.AppendLine();
        sb.AppendLine("Category,ItemsSold,Revenue");
        foreach (var c in report.ByCategory)
        {
            sb.AppendLine(string.Join(",",
                Esc(c.Category),
                c.ItemsSold.ToString(CultureInfo.InvariantCulture),
                Fmt(c.Revenue)));
        }

        sb.AppendLine();
        sb.AppendLine("Product,Variant,Sku,Category,QtySold,LineDiscount,Revenue,Cost,Profit,GstCollected");
        foreach (var p in report.ByProductVariant)
        {
            sb.AppendLine(string.Join(",",
                Esc(p.ItemName),
                Esc(p.VariantName ?? ""),
                Esc(p.Sku ?? ""),
                Esc(p.Category),
                p.QtySold.ToString(CultureInfo.InvariantCulture),
                Fmt(p.LineDiscountAmount),
                Fmt(p.Revenue),
                Fmt(p.Cost),
                Fmt(p.Profit),
                Fmt(p.GstCollected)));
        }

        return sb.ToString();
    }

    public static byte[] ToXlsx(DateRangeSalesReportDto report)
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
                    new[] { Txt("Line Filtered"), Txt(report.IsLineFiltered ? "YES" : "NO") },
                    new[] { Txt("Revenue"), Num(report.Sales.Revenue) },
                    new[] { Txt("Buying Cost"), Num(report.Sales.BuyingCost) },
                    new[] { Txt("Profit"), Num(report.Sales.Profit) },
                    new[] { Txt("GST Collected"), Num(report.Sales.GstCollected) },
                    new[] { Txt("Invoice Count"), Int(report.Sales.InvoiceCount) },
                    new[] { Txt("Items Sold"), Num(report.Sales.ItemsSold) },
                    new[] { Txt("Total Collected"), Num(report.CollectedAmount) },
                    new[] { Txt("Outstanding Amount"), Num(report.OutstandingAmount) },
                    new[] { Txt("Savings Deposits (Separate Liability)"), Num(report.SavingsDepositsCollected) }
                }),
            new(
                "By Branch",
                new[] { "Branch", "Revenue", "BuyingCost", "Profit", "GstCollected", "InvoiceCount", "ItemsSold", "CollectedAmount", "OutstandingAmount", "SavingsDepositsCollected" },
                report.ByBranch.Select(b => (IReadOnlyList<OpeningBalanceXlsxCodec.CellSpec>)new[]
                {
                    Txt(b.BranchName), Num(b.Sales.Revenue), Num(b.Sales.BuyingCost), Num(b.Sales.Profit),
                    Num(b.Sales.GstCollected), Int(b.Sales.InvoiceCount), Num(b.Sales.ItemsSold),
                    Num(b.CollectedAmount), Num(b.OutstandingAmount), Num(b.SavingsDepositsCollected)
                }).ToList()),
            new(
                "By Category",
                new[] { "Category", "ItemsSold", "Revenue" },
                report.ByCategory.Select(c => (IReadOnlyList<OpeningBalanceXlsxCodec.CellSpec>)new[]
                {
                    Txt(c.Category), Num(c.ItemsSold), Num(c.Revenue)
                }).ToList()),
            new(
                "By Product Variant",
                new[] { "Product", "Variant", "Sku", "Category", "QtySold", "LineDiscount", "Revenue", "Cost", "Profit", "GstCollected" },
                report.ByProductVariant.Select(p => (IReadOnlyList<OpeningBalanceXlsxCodec.CellSpec>)new[]
                {
                    Txt(p.ItemName), Txt(p.VariantName ?? ""), Txt(p.Sku ?? ""), Txt(p.Category),
                    Num(p.QtySold), Num(p.LineDiscountAmount), Num(p.Revenue), Num(p.Cost), Num(p.Profit), Num(p.GstCollected)
                }).ToList())
        };

        return OpeningBalanceXlsxCodec.WriteWorkbookTyped(sheets);
    }

    private static string Esc(string? value) => ReportAggregationHelpers.EscapeCsvText(value);
    private static string Fmt(decimal value) => ReportAggregationHelpers.FormatCsvDecimal(value);
}
