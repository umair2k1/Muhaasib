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
        static OpeningBalanceXlsxCodec.CellSpec Txt(string? v) => OpeningBalanceXlsxCodec.CellSpec.FromText(v);
        static OpeningBalanceXlsxCodec.CellSpec Num(decimal v) => OpeningBalanceXlsxCodec.CellSpec.FromDecimal(v);
        static OpeningBalanceXlsxCodec.CellSpec Int(long v) => OpeningBalanceXlsxCodec.CellSpec.FromInt(v);

        var r = report.Reconciliation;
        var sheets = new List<OpeningBalanceXlsxCodec.TypedSheetSpec>
        {
            new(
                "Summary",
                new[] { "Metric", "Value" },
                new List<IReadOnlyList<OpeningBalanceXlsxCodec.CellSpec>>
                {
                    new[] { Txt("Period"), Txt($"{report.From:yyyy-MM-dd} to {report.To:yyyy-MM-dd}") },
                    new[] { Txt("Total Entries"), Int(r.TotalEntries) },
                    new[] { Txt("Grand Total Debit"), Num(r.GrandTotalDebit) },
                    new[] { Txt("Grand Total Credit"), Num(r.GrandTotalCredit) },
                    new[] { Txt("Net Movement"), Num(r.NetMovement) },
                    new[] { Txt("Classification Totals Reconciled"), Txt(r.IsClassificationTotalsReconciled ? "YES" : "NO") },
                    new[] { Txt("Internal Transfers Balanced"), Txt(r.IsInternalTransfersBalanced ? "YES" : "NO") },
                    new[] { Txt("Savings Transfers Balanced"), Txt(r.IsSavingsTransfersBalanced ? "YES" : "NO") },
                    new[] { Txt("Opening Balances Balanced"), Txt(r.IsOpeningBalancesBalanced ? "YES" : "NO") },
                    new[] { Txt("Overall Balanced"), Txt(r.IsBalanced ? "YES" : "NO") },
                    new[] { Txt("Gross Sales Revenue"), Num(r.GrossSalesRevenue) },
                    new[] { Txt("Sales Reversals"), Num(r.SalesReversals) },
                    new[] { Txt("Net Sales Revenue"), Num(r.NetSalesRevenue) },
                    new[] { Txt("Customer Payments Total"), Num(r.CustomerPaymentsTotal) },
                    new[] { Txt("Savings Deposits Total (Separate Liability)"), Num(r.SavingsDepositsTotal) },
                    new[] { Txt("Employee Advances Disbursed"), Num(r.EmployeeAdvancesDisbursed) },
                    new[] { Txt("Employee Advances Repaid"), Num(r.EmployeeAdvancesRepaid) },
                    new[] { Txt("Liability Payments Total"), Num(r.LiabilityPaymentsTotal) },
                    new[] { Txt("Internal Transfers Volume"), Num(r.InternalTransfersTotal) },
                    new[] { Txt("Expenses Total"), Num(r.ExpensesTotal) },
                    new[] { Txt("Purchases Total"), Num(r.PurchasesTotal) },
                    new[] { Txt("Supplier Payments Total"), Num(r.SupplierPaymentsTotal) },
                    new[] { Txt("Supplier Returns Total"), Num(r.SupplierReturnsTotal) }
                }),
            new(
                "By Classification",
                new[] { "Classification", "Label", "EntryCount", "TotalDebit", "TotalCredit", "NetAmount", "AffectsRevenue", "IsSelfBalancing" },
                report.ByClassification.Select(s => (IReadOnlyList<OpeningBalanceXlsxCodec.CellSpec>)new[]
                {
                    Txt(s.Classification),
                    Txt(s.Label),
                    Int(s.EntryCount),
                    Num(s.TotalDebit),
                    Num(s.TotalCredit),
                    Num(s.NetAmount),
                    Txt(s.AffectsRevenue ? "YES" : "NO"),
                    Txt(s.IsSelfBalancing ? "YES" : "NO")
                }).ToList()),
            new(
                "Ledger Entries",
                new[] { "EntryDate", "Classification", "Label", "EntryType", "SourceModule", "ReferenceId", "Branch", "Description", "Debit", "Credit", "PaymentMode" },
                report.Entries.Select(e => (IReadOnlyList<OpeningBalanceXlsxCodec.CellSpec>)new[]
                {
                    Txt(e.EntryDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                    Txt(e.Classification),
                    Txt(e.ClassificationLabel),
                    Txt(e.EntryType),
                    Txt(e.SourceModule),
                    Txt(e.ReferenceId),
                    Txt(e.BranchName ?? ""),
                    Txt(e.Description),
                    Num(e.Debit),
                    Num(e.Credit),
                    Txt(e.PaymentMode ?? "")
                }).ToList())
        };

        return OpeningBalanceXlsxCodec.WriteWorkbookTyped(sheets);
    }

    private static string Esc(string? value) => ReportAggregationHelpers.EscapeCsvText(value);
    private static string Fmt(decimal value) => ReportAggregationHelpers.FormatCsvDecimal(value);
}
