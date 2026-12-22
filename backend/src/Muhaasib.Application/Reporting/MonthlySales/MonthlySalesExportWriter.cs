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
        var sheets = new List<OpeningBalanceXlsxCodec.SheetSpec>
        {
            new(
                "Summary",
                new[] { "Metric", "Value" },
                new List<IReadOnlyList<string>>
                {
                    new[] { "Period", $"{report.PeriodStart:yyyy-MM-dd} to {report.PeriodEnd:yyyy-MM-dd}" },
                    new[] { "Revenue", Fmt(report.Sales.Revenue) },
                    new[] { "Buying Cost", Fmt(report.Sales.BuyingCost) },
                    new[] { "Profit", Fmt(report.Sales.Profit) },
                    new[] { "GST Collected", Fmt(report.Sales.GstCollected) },
                    new[] { "Invoice Count", report.Sales.InvoiceCount.ToString(CultureInfo.InvariantCulture) },
                    new[] { "Items Sold", report.Sales.ItemsSold.ToString(CultureInfo.InvariantCulture) },
                    new[] { "Cash Payments", Fmt(report.Payments.Cash) },
                    new[] { "UPI Payments", Fmt(report.Payments.Upi) },
                    new[] { "Debit Card Payments", Fmt(report.Payments.DebitCard) },
                    new[] { "Credit Card Payments", Fmt(report.Payments.CreditCard) },
                    new[] { "Other Payments", Fmt(report.Payments.Other) },
                    new[] { "Total Collected", Fmt(report.CollectedAmount) },
                    new[] { "Outstanding Amount", Fmt(report.OutstandingAmount) },
                    new[] { "Savings Deposits (Separate Liability)", Fmt(report.SavingsDepositsCollected) }
                }),
            new(
                "By Branch",
                new[] { "Branch", "Revenue", "BuyingCost", "Profit", "GstCollected", "InvoiceCount", "ItemsSold", "CollectedAmount", "OutstandingAmount", "SavingsDepositsCollected" },
                report.ByBranch.Select(b => (IReadOnlyList<string>)new[]
                {
                    b.BranchName,
                    Fmt(b.Sales.Revenue),
                    Fmt(b.Sales.BuyingCost),
                    Fmt(b.Sales.Profit),
                    Fmt(b.Sales.GstCollected),
                    b.Sales.InvoiceCount.ToString(CultureInfo.InvariantCulture),
                    b.Sales.ItemsSold.ToString(CultureInfo.InvariantCulture),
                    Fmt(b.CollectedAmount),
                    Fmt(b.OutstandingAmount),
                    Fmt(b.SavingsDepositsCollected)
                }).ToList()),
            new(
                "By Category",
                new[] { "Category", "ItemsSold", "Revenue" },
                report.ByCategory.Select(c => (IReadOnlyList<string>)new[]
                {
                    c.Category,
                    c.ItemsSold.ToString(CultureInfo.InvariantCulture),
                    Fmt(c.Revenue)
                }).ToList()),
            new(
                "By Product",
                new[] { "Product", "Category", "QtySold", "Revenue", "Cost", "Profit", "GstCollected" },
                report.ByProduct.Select(p => (IReadOnlyList<string>)new[]
                {
                    p.ItemName,
                    p.Category,
                    p.QtySold.ToString(CultureInfo.InvariantCulture),
                    Fmt(p.Revenue),
                    Fmt(p.Cost),
                    Fmt(p.Profit),
                    Fmt(p.GstCollected)
                }).ToList()),
            new(
                "Daily Breakdown",
                new[] { "Date", "Revenue", "BuyingCost", "Profit", "GstCollected", "InvoiceCount", "ItemsSold", "CollectedAmount", "OutstandingAmount", "SavingsDepositsCollected" },
                report.DailyBreakdown.Select(d => (IReadOnlyList<string>)new[]
                {
                    d.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    Fmt(d.Sales.Revenue),
                    Fmt(d.Sales.BuyingCost),
                    Fmt(d.Sales.Profit),
                    Fmt(d.Sales.GstCollected),
                    d.Sales.InvoiceCount.ToString(CultureInfo.InvariantCulture),
                    d.Sales.ItemsSold.ToString(CultureInfo.InvariantCulture),
                    Fmt(d.CollectedAmount),
                    Fmt(d.OutstandingAmount),
                    Fmt(d.SavingsDepositsCollected)
                }).ToList())
        };

        return OpeningBalanceXlsxCodec.WriteWorkbook(sheets);
    }

    private static string Esc(string? value) => ReportAggregationHelpers.EscapeCsvText(value);
    private static string Fmt(decimal value) => ReportAggregationHelpers.FormatCsvDecimal(value);
}
