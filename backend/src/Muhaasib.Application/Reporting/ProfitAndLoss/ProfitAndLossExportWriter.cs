using System.Text;
using Muhaasib.Application.OpeningBalances;

namespace Muhaasib.Application.Reporting.ProfitAndLoss;

public static class ProfitAndLossExportWriter
{
    public static string ToCsv(ProfitAndLossReportDto report)
    {
        var s = report.Summary;
        var ex = report.ExcludedNonPnlItems;
        var sb = new StringBuilder();
        sb.AppendLine($"Profit & Loss Summary,{report.From:yyyy-MM-dd},{report.To:yyyy-MM-dd}");
        sb.AppendLine();

        sb.AppendLine("LineItem,Amount");
        sb.AppendLine($"Gross Sales (Before Discounts),{Fmt(s.GrossSalesBeforeDiscounts)}");
        sb.AppendLine($"Less: Line Discounts,{Fmt(s.LineDiscounts)}");
        sb.AppendLine($"Less: Regular Bill Discounts,{Fmt(s.RegularBillDiscounts)}");
        sb.AppendLine($"Less: Savings Benefit Discounts,{Fmt(s.SavingsBenefitDiscounts)}");
        sb.AppendLine($"Total Discounts,{Fmt(s.TotalDiscounts)}");
        sb.AppendLine($"Gross Sales Revenue (After Discounts),{Fmt(s.GrossSalesRevenue)}");
        sb.AppendLine($"Less: Sales Returns / Voids / Exchanges,{Fmt(s.SalesReturns)}");
        sb.AppendLine($"Net Sales Revenue,{Fmt(s.NetSalesRevenue)}");
        sb.AppendLine($"Gross COGS (Pooled WAC),{Fmt(s.GrossCogs)}");
        sb.AppendLine($"Less: Returned Sellable Stock COGS,{Fmt(s.ReturnedSellableCogs)}");
        sb.AppendLine($"Net COGS,{Fmt(s.NetCogs)}");
        sb.AppendLine($"Returned Damaged Value (Info),{Fmt(s.ReturnedDamagedValue)}");
        sb.AppendLine($"Purchase Returns Total,{Fmt(s.PurchaseReturnsTotal)}");
        sb.AppendLine($"Purchase Returns Cost Basis,{Fmt(s.PurchaseReturnsCostBasis)}");
        sb.AppendLine($"Purchase Return Variance,{Fmt(s.PurchaseReturnVariance)}");
        sb.AppendLine($"Gross Profit,{Fmt(s.GrossProfit)}");
        sb.AppendLine($"Less: Operating Expenses,{Fmt(s.OperatingExpenses)}");
        sb.AppendLine($"Unassigned Operating Expenses,{Fmt(report.UnassignedOperatingExpenses)}");
        sb.AppendLine($"Net Profit,{Fmt(s.NetProfit)}");

        sb.AppendLine();
        sb.AppendLine("ExpensesByCategory,Amount");
        foreach (var e in report.ExpensesByCategory)
        {
            sb.AppendLine($"{Esc(e.Category)},{Fmt(e.Amount)}");
        }

        sb.AppendLine();
        sb.AppendLine("ExcludedNonPnlItem,Amount");
        sb.AppendLine($"Savings Deposits (Liability),{Fmt(ex.SavingsDeposits)}");
        sb.AppendLine($"Employee Advances Disbursed (Receivable),{Fmt(ex.EmployeeAdvancesDisbursed)}");
        sb.AppendLine($"Employee Advances Repaid,{Fmt(ex.EmployeeAdvancesRepaid)}");
        sb.AppendLine($"Internal Transfers,{Fmt(ex.InternalTransfers)}");
        sb.AppendLine($"Customer Payments Received (Non-Revenue Cash),{Fmt(ex.CustomerPaymentsReceived)}");
        sb.AppendLine($"Standalone Udhaari - Unitemized Credit (Non-Revenue),{Fmt(ex.ManualUdhaariUnitemized)}");
        sb.AppendLine($"Standalone Udhaari - Cash Given (Non-Revenue),{Fmt(ex.ManualUdhaariCashGiven)}");

        sb.AppendLine();
        sb.AppendLine("Branch,GrossSalesRevenue,TotalDiscounts,SalesReturns,NetSalesRevenue,NetCogs,PurchaseReturnVariance,GrossProfit,OperatingExpenses,NetProfit");
        foreach (var b in report.ByBranch)
        {
            var m = b.Metrics;
            sb.AppendLine(string.Join(",",
                Esc(b.BranchName),
                Fmt(m.GrossSalesRevenue),
                Fmt(m.TotalDiscounts),
                Fmt(m.SalesReturns),
                Fmt(m.NetSalesRevenue),
                Fmt(m.NetCogs),
                Fmt(m.PurchaseReturnVariance),
                Fmt(m.GrossProfit),
                Fmt(m.OperatingExpenses),
                Fmt(m.NetProfit)));
        }

        return sb.ToString();
    }

    public static byte[] ToXlsx(ProfitAndLossReportDto report)
    {
        static OpeningBalanceXlsxCodec.CellSpec Txt(string? v) => OpeningBalanceXlsxCodec.CellSpec.FromText(v);
        static OpeningBalanceXlsxCodec.CellSpec Num(decimal v) => OpeningBalanceXlsxCodec.CellSpec.FromDecimal(v);

        var s = report.Summary;
        var ex = report.ExcludedNonPnlItems;
        var sheets = new List<OpeningBalanceXlsxCodec.TypedSheetSpec>
        {
            new(
                "P&L Summary",
                new[] { "LineItem", "Amount" },
                new List<IReadOnlyList<OpeningBalanceXlsxCodec.CellSpec>>
                {
                    new[] { Txt("Period"), Txt($"{report.From:yyyy-MM-dd} to {report.To:yyyy-MM-dd}") },
                    new[] { Txt("Gross Sales (Before Discounts)"), Num(s.GrossSalesBeforeDiscounts) },
                    new[] { Txt("Less: Line Discounts"), Num(s.LineDiscounts) },
                    new[] { Txt("Less: Regular Bill Discounts"), Num(s.RegularBillDiscounts) },
                    new[] { Txt("Less: Savings Benefit Discounts"), Num(s.SavingsBenefitDiscounts) },
                    new[] { Txt("Total Discounts"), Num(s.TotalDiscounts) },
                    new[] { Txt("Gross Sales Revenue (After Discounts)"), Num(s.GrossSalesRevenue) },
                    new[] { Txt("Less: Sales Returns / Voids / Exchanges"), Num(s.SalesReturns) },
                    new[] { Txt("Net Sales Revenue"), Num(s.NetSalesRevenue) },
                    new[] { Txt("Gross COGS (Pooled WAC)"), Num(s.GrossCogs) },
                    new[] { Txt("Less: Returned Sellable Stock COGS"), Num(s.ReturnedSellableCogs) },
                    new[] { Txt("Net COGS"), Num(s.NetCogs) },
                    new[] { Txt("Returned Damaged Value (Info)"), Num(s.ReturnedDamagedValue) },
                    new[] { Txt("Purchase Returns Total"), Num(s.PurchaseReturnsTotal) },
                    new[] { Txt("Purchase Returns Cost Basis"), Num(s.PurchaseReturnsCostBasis) },
                    new[] { Txt("Purchase Return Variance"), Num(s.PurchaseReturnVariance) },
                    new[] { Txt("Gross Profit"), Num(s.GrossProfit) },
                    new[] { Txt("Less: Operating Expenses"), Num(s.OperatingExpenses) },
                    new[] { Txt("Unassigned Operating Expenses"), Num(report.UnassignedOperatingExpenses) },
                    new[] { Txt("Net Profit"), Num(s.NetProfit) }
                }),
            new(
                "By Branch",
                new[] { "Branch", "GrossSalesRevenue", "TotalDiscounts", "SalesReturns", "NetSalesRevenue", "NetCogs", "PurchaseReturnVariance", "GrossProfit", "OperatingExpenses", "NetProfit" },
                report.ByBranch.Select(b => (IReadOnlyList<OpeningBalanceXlsxCodec.CellSpec>)new[]
                {
                    Txt(b.BranchName), Num(b.Metrics.GrossSalesRevenue), Num(b.Metrics.TotalDiscounts),
                    Num(b.Metrics.SalesReturns), Num(b.Metrics.NetSalesRevenue), Num(b.Metrics.NetCogs),
                    Num(b.Metrics.PurchaseReturnVariance), Num(b.Metrics.GrossProfit),
                    Num(b.Metrics.OperatingExpenses), Num(b.Metrics.NetProfit)
                }).ToList()),
            new(
                "Expenses",
                new[] { "Category", "Amount" },
                report.ExpensesByCategory.Select(e => (IReadOnlyList<OpeningBalanceXlsxCodec.CellSpec>)new[]
                {
                    Txt(e.Category), Num(e.Amount)
                }).ToList()),
            new(
                "Excluded Non-P&L",
                new[] { "Item", "Amount" },
                new List<IReadOnlyList<OpeningBalanceXlsxCodec.CellSpec>>
                {
                    new[] { Txt("Savings Deposits (Liability)"), Num(ex.SavingsDeposits) },
                    new[] { Txt("Employee Advances Disbursed (Receivable)"), Num(ex.EmployeeAdvancesDisbursed) },
                    new[] { Txt("Employee Advances Repaid"), Num(ex.EmployeeAdvancesRepaid) },
                    new[] { Txt("Internal Transfers"), Num(ex.InternalTransfers) },
                    new[] { Txt("Customer Payments Received (Non-Revenue Cash)"), Num(ex.CustomerPaymentsReceived) },
                    new[] { Txt("Standalone Udhaari - Unitemized Credit (Non-Revenue)"), Num(ex.ManualUdhaariUnitemized) },
                    new[] { Txt("Standalone Udhaari - Cash Given (Non-Revenue)"), Num(ex.ManualUdhaariCashGiven) }
                })
        };

        return OpeningBalanceXlsxCodec.WriteWorkbookTyped(sheets);
    }

    private static string Esc(string? value) => ReportAggregationHelpers.EscapeCsvText(value);
    private static string Fmt(decimal value) => ReportAggregationHelpers.FormatCsvDecimal(value);
}
