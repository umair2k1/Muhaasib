using System.Globalization;
using System.Text;
using Muhaasib.Application.OpeningBalances;

namespace Muhaasib.Application.Reporting.BusinessLedger;

public static class BusinessLedgerExportWriter
{
    public static string ToCsv(CompleteBusinessLedgerDto report)
    {
        var sb = new StringBuilder();
        sb.AppendLine("EntryDate,Classification,ClassificationLabel,EntryType,SourceModule,ReferenceId,BranchName,Description,Debit,Credit,PaymentMode");

        foreach (var e in report.Entries)
        {
            sb.AppendLine(string.Join(",",
                e.EntryDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                Esc(e.Classification),
                Esc(e.ClassificationLabel),
                Esc(e.EntryType),
                Esc(e.SourceModule),
                Esc(e.ReferenceId),
                Esc(e.BranchName ?? ""),
                Esc(e.Description),
                Fmt(e.Debit),
                Fmt(e.Credit),
                Esc(e.PaymentMode ?? "")));
        }

        sb.AppendLine(string.Join(",",
            "",
            "TOTAL",
            "Trial Balance Totals",
            "",
            "",
            report.Reconciliation.TotalEntries.ToString(CultureInfo.InvariantCulture),
            "",
            report.Reconciliation.IsBalanced ? "BALANCED" : "UNBALANCED",
            Fmt(report.Reconciliation.GrandTotalDebit),
            Fmt(report.Reconciliation.GrandTotalCredit),
            ""));

        sb.AppendLine();
        sb.AppendLine("Classification,Label,EntryCount,TotalDebit,TotalCredit,NetAmount,AffectsRevenue,IsSelfBalancing");
        foreach (var s in report.ByClassification)
        {
            sb.AppendLine(string.Join(",",
                Esc(s.Classification),
                Esc(s.Label),
                s.EntryCount.ToString(CultureInfo.InvariantCulture),
                Fmt(s.TotalDebit),
                Fmt(s.TotalCredit),
                Fmt(s.NetAmount),
                s.AffectsRevenue ? "true" : "false",
                s.IsSelfBalancing ? "true" : "false"));
        }

        return sb.ToString();
    }

    public static byte[] ToXlsx(CompleteBusinessLedgerDto report)
    {
        var r = report.Reconciliation;
        var sheets = new List<OpeningBalanceXlsxCodec.SheetSpec>
        {
            new(
                "Summary",
                new[] { "Metric", "Value" },
                new List<IReadOnlyList<string>>
                {
                    new[] { "Period", $"{report.From:yyyy-MM-dd} to {report.To:yyyy-MM-dd}" },
                    new[] { "Total Entries", r.TotalEntries.ToString(CultureInfo.InvariantCulture) },
                    new[] { "Grand Total Debit", Fmt(r.GrandTotalDebit) },
                    new[] { "Grand Total Credit", Fmt(r.GrandTotalCredit) },
                    new[] { "Net Movement", Fmt(r.NetMovement) },
                    new[] { "Classification Totals Reconciled", r.IsClassificationTotalsReconciled ? "YES" : "NO" },
                    new[] { "Internal Transfers Balanced", r.IsInternalTransfersBalanced ? "YES" : "NO" },
                    new[] { "Savings Transfers Balanced", r.IsSavingsTransfersBalanced ? "YES" : "NO" },
                    new[] { "Opening Balances Balanced", r.IsOpeningBalancesBalanced ? "YES" : "NO" },
                    new[] { "Overall Balanced", r.IsBalanced ? "YES" : "NO" },
                    new[] { "Gross Sales Revenue", Fmt(r.GrossSalesRevenue) },
                    new[] { "Sales Reversals", Fmt(r.SalesReversals) },
                    new[] { "Net Sales Revenue", Fmt(r.NetSalesRevenue) },
                    new[] { "Customer Payments Total", Fmt(r.CustomerPaymentsTotal) },
                    new[] { "Savings Deposits Total (Separate Liability)", Fmt(r.SavingsDepositsTotal) },
                    new[] { "Employee Advances Disbursed", Fmt(r.EmployeeAdvancesDisbursed) },
                    new[] { "Employee Advances Repaid", Fmt(r.EmployeeAdvancesRepaid) },
                    new[] { "Liability Payments Total", Fmt(r.LiabilityPaymentsTotal) },
                    new[] { "Internal Transfers Volume", Fmt(r.InternalTransfersTotal) },
                    new[] { "Expenses Total", Fmt(r.ExpensesTotal) },
                    new[] { "Purchases Total", Fmt(r.PurchasesTotal) },
                    new[] { "Supplier Payments Total", Fmt(r.SupplierPaymentsTotal) },
                    new[] { "Supplier Returns Total", Fmt(r.SupplierReturnsTotal) }
                }),
            new(
                "By Classification",
                new[] { "Classification", "Label", "EntryCount", "TotalDebit", "TotalCredit", "NetAmount", "AffectsRevenue", "IsSelfBalancing" },
                report.ByClassification.Select(s => (IReadOnlyList<string>)new[]
                {
                    s.Classification,
                    s.Label,
                    s.EntryCount.ToString(CultureInfo.InvariantCulture),
                    Fmt(s.TotalDebit),
                    Fmt(s.TotalCredit),
                    Fmt(s.NetAmount),
                    s.AffectsRevenue ? "YES" : "NO",
                    s.IsSelfBalancing ? "YES" : "NO"
                }).ToList()),
            new(
                "Ledger Entries",
                new[] { "EntryDate", "Classification", "Label", "EntryType", "SourceModule", "ReferenceId", "Branch", "Description", "Debit", "Credit", "PaymentMode" },
                report.Entries.Select(e => (IReadOnlyList<string>)new[]
                {
                    e.EntryDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    e.Classification,
                    e.ClassificationLabel,
                    e.EntryType,
                    e.SourceModule,
                    e.ReferenceId,
                    e.BranchName ?? "",
                    e.Description,
                    Fmt(e.Debit),
                    Fmt(e.Credit),
                    e.PaymentMode ?? ""
                }).ToList())
        };

        return OpeningBalanceXlsxCodec.WriteWorkbook(sheets);
    }

    private static string Esc(string? value) => ReportAggregationHelpers.EscapeCsvText(value);
    private static string Fmt(decimal value) => ReportAggregationHelpers.FormatCsvDecimal(value);
}
