using System.Globalization;
using System.Text;
using Muhaasib.Application.OpeningBalances;

namespace Muhaasib.Application.Reporting.MonthlySales;

public static class MonthlySalesExportWriter
{
    public static string ToCsv(MonthlySalesReportDto report)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Monthly Sales Report,{report.Year:0000}-{report.Month:00}");
        sb.AppendLine($"Period,{report.PeriodStart:yyyy-MM-dd},{report.PeriodEnd:yyyy-MM-dd}");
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
        sb.AppendLine("Product,Category,QtySold,Revenue,Cost,Profit,GstCollected");
        foreach (var p in report.ByProduct)
        {
            sb.AppendLine(string.Join(",",
                Esc(p.ItemName),
                Esc(p.Category),
                p.QtySold.ToString(CultureInfo.InvariantCulture),
                Fmt(p.Revenue),
                Fmt(p.Cost),
                Fmt(p.Profit),
                Fmt(p.GstCollected)));
        }

        sb.AppendLine();
        sb.AppendLine("Date,Revenue,BuyingCost,Profit,GstCollected,InvoiceCount,ItemsSold,CollectedAmount,OutstandingAmount,SavingsDepositsCollected");
        foreach (var d in report.DailyBreakdown)
        {
            sb.AppendLine(string.Join(",",
                d.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                Fmt(d.Sales.Revenue),
                Fmt(d.Sales.BuyingCost),
                Fmt(d.Sales.Profit),
                Fmt(d.Sales.GstCollected),
                d.Sales.InvoiceCount.ToString(CultureInfo.InvariantCulture),
                d.Sales.ItemsSold.ToString(CultureInfo.InvariantCulture),
                Fmt(d.CollectedAmount),
                Fmt(d.OutstandingAmount),
                Fmt(d.SavingsDepositsCollected)));
        }

        return sb.ToString();
    }

    public static byte[] ToXlsx(MonthlySalesReportDto report)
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
                    new[] { Txt("Period"), Txt($"{report.PeriodStart:yyyy-MM-dd} to {report.PeriodEnd:yyyy-MM-dd}") },
                    new[] { Txt("Revenue"), Num(report.Sales.Revenue) },
                    new[] { Txt("Buying Cost"), Num(report.Sales.BuyingCost) },
                    new[] { Txt("Profit"), Num(report.Sales.Profit) },
                    new[] { Txt("GST Collected"), Num(report.Sales.GstCollected) },
                    new[] { Txt("Invoice Count"), Int(report.Sales.InvoiceCount) },
                    new[] { Txt("Items Sold"), Int(report.Sales.ItemsSold) },
                    new[] { Txt("Cash Payments"), Num(report.Payments.Cash) },
                    new[] { Txt("UPI Payments"), Num(report.Payments.Upi) },
                    new[] { Txt("Debit Card Payments"), Num(report.Payments.DebitCard) },
                    new[] { Txt("Credit Card Payments"), Num(report.Payments.CreditCard) },
                    new[] { Txt("Other Payments"), Num(report.Payments.Other) },
                    new[] { Txt("Total Collected"), Num(report.CollectedAmount) },
                    new[] { Txt("Outstanding Amount"), Num(report.OutstandingAmount) },
                    new[] { Txt("Savings Deposits (Separate Liability)"), Num(report.SavingsDepositsCollected) }
                }),
            new(
                "By Branch",
                new[] { "Branch", "Revenue", "BuyingCost", "Profit", "GstCollected", "InvoiceCount", "ItemsSold", "CollectedAmount", "OutstandingAmount", "SavingsDepositsCollected" },
                report.ByBranch.Select(b => (IReadOnlyList<OpeningBalanceXlsxCodec.CellSpec>)new[]
                {
                    Txt(b.BranchName),
                    Num(b.Sales.Revenue),
                    Num(b.Sales.BuyingCost),
                    Num(b.Sales.Profit),
                    Num(b.Sales.GstCollected),
                    Int(b.Sales.InvoiceCount),
                    Int(b.Sales.ItemsSold),
                    Num(b.CollectedAmount),
                    Num(b.OutstandingAmount),
                    Num(b.SavingsDepositsCollected)
                }).ToList()),
            new(
                "By Category",
                new[] { "Category", "ItemsSold", "Revenue" },
                report.ByCategory.Select(c => (IReadOnlyList<OpeningBalanceXlsxCodec.CellSpec>)new[]
                {
                    Txt(c.Category),
                    Int(c.ItemsSold),
                    Num(c.Revenue)
                }).ToList()),
            new(
                "By Product",
                new[] { "Product", "Category", "QtySold", "Revenue", "Cost", "Profit", "GstCollected" },
                report.ByProduct.Select(p => (IReadOnlyList<OpeningBalanceXlsxCodec.CellSpec>)new[]
                {
                    Txt(p.ItemName),
                    Txt(p.Category),
                    Int(p.QtySold),
                    Num(p.Revenue),
                    Num(p.Cost),
                    Num(p.Profit),
                    Num(p.GstCollected)
                }).ToList()),
            new(
                "Daily Breakdown",
                new[] { "Date", "Revenue", "BuyingCost", "Profit", "GstCollected", "InvoiceCount", "ItemsSold", "CollectedAmount", "OutstandingAmount", "SavingsDepositsCollected" },
                report.DailyBreakdown.Select(d => (IReadOnlyList<OpeningBalanceXlsxCodec.CellSpec>)new[]
                {
                    Txt(d.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                    Num(d.Sales.Revenue),
                    Num(d.Sales.BuyingCost),
                    Num(d.Sales.Profit),
                    Num(d.Sales.GstCollected),
                    Int(d.Sales.InvoiceCount),
                    Int(d.Sales.ItemsSold),
                    Num(d.CollectedAmount),
                    Num(d.OutstandingAmount),
                    Num(d.SavingsDepositsCollected)
                }).ToList())
        };

        return OpeningBalanceXlsxCodec.WriteWorkbookTyped(sheets);
    }

    private static string Esc(string? value) => ReportAggregationHelpers.EscapeCsvText(value);
    private static string Fmt(decimal value) => ReportAggregationHelpers.FormatCsvDecimal(value);
}
