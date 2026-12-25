using System.Text;
using Muhaasib.Application.OpeningBalances;

namespace Muhaasib.Application.Reporting.GstSummary;

public static class GstSummaryExportWriter
{
    public static string ToCsv(GstSummaryReportDto report)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Section,Branch,Gstin,Hsn,GstRate,Qty,TaxableValue,Cgst,Sgst,Igst,TotalGst,GrossTotal,Notice");

        foreach (var b in report.ByBranch)
        {
            AppendBranchRow(sb, "OutwardTaxable", b.BranchName, b.Gstin, b.OutwardTaxableSupplies, report.ComplianceNotice);
            if (b.ExemptBillOfSupplyTotal != 0m)
            {
                sb.AppendLine(string.Join(",",
                    "ExemptBillOfSupply",
                    ReportAggregationHelpers.EscapeCsvText(b.BranchName),
                    ReportAggregationHelpers.EscapeCsvText(b.Gstin),
                    "", "", "",
                    ReportAggregationHelpers.FormatCsvDecimal(b.ExemptBillOfSupplyTotal),
                    "0.00", "0.00", "0.00", "0.00",
                    ReportAggregationHelpers.FormatCsvDecimal(b.ExemptBillOfSupplyTotal),
                    ReportAggregationHelpers.EscapeCsvText(report.ComplianceNotice)));
            }
            AppendBranchRow(sb, "CreditNotes", b.BranchName, b.Gstin, b.CreditNotes, "");
            AppendBranchRow(sb, "NetOutwardTax", b.BranchName, b.Gstin, b.NetOutwardTax, "");
            AppendBranchRow(sb, "DebitNotes", b.BranchName, b.Gstin, b.DebitNotes, "");
        }

        AppendBranchRow(sb, "TOTAL_NetOutwardTax", "ALL", "", report.NetOutwardTax, report.ComplianceNotice);
        AppendBranchRow(sb, "TOTAL_DebitNotes", "ALL", "", report.DebitNotes, "");

        foreach (var h in report.HsnSummary)
        {
            sb.AppendLine(string.Join(",",
                "HSN",
                "", "",
                ReportAggregationHelpers.EscapeCsvText(h.Hsn),
                ReportAggregationHelpers.FormatCsvDecimal(h.GstRate),
                h.Qty.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ReportAggregationHelpers.FormatCsvDecimal(h.TaxableValue),
                ReportAggregationHelpers.FormatCsvDecimal(h.Cgst),
                ReportAggregationHelpers.FormatCsvDecimal(h.Sgst),
                ReportAggregationHelpers.FormatCsvDecimal(h.Igst),
                ReportAggregationHelpers.FormatCsvDecimal(h.Cgst + h.Sgst + h.Igst),
                ReportAggregationHelpers.FormatCsvDecimal(h.TotalValue),
                ""));
        }

        return sb.ToString();
    }

    public static byte[] ToXlsx(GstSummaryReportDto report)
    {
        static OpeningBalanceXlsxCodec.CellSpec Txt(string? v) => OpeningBalanceXlsxCodec.CellSpec.FromText(v);
        static OpeningBalanceXlsxCodec.CellSpec Num(decimal v) => OpeningBalanceXlsxCodec.CellSpec.FromDecimal(v);

        var summaryRows = new List<IReadOnlyList<OpeningBalanceXlsxCodec.CellSpec>>
        {
            new[] { Txt("Notice"), Txt(report.ComplianceNotice), Txt(""), Num(0m), Num(0m), Num(0m), Num(0m), Num(0m), Num(0m) },
            new[] { Txt("Period"), Txt($"{report.From:yyyy-MM-dd} to {report.To:yyyy-MM-dd}"), Txt(""), Num(0m), Num(0m), Num(0m), Num(0m), Num(0m), Num(0m) }
        };

        foreach (var b in report.ByBranch)
        {
            AddTotalsRow(summaryRows, b.BranchName, b.Gstin, "Outward Taxable", b.OutwardTaxableSupplies);
            if (b.ExemptBillOfSupplyTotal != 0m)
            {
                AddTotalsRow(
                    summaryRows,
                    b.BranchName,
                    b.Gstin,
                    "Exempt Bill of Supply",
                    new GstTaxTotalsDto(b.ExemptBillOfSupplyTotal, 0m, 0m, 0m, 0m, b.ExemptBillOfSupplyTotal));
            }
            AddTotalsRow(summaryRows, b.BranchName, b.Gstin, "Credit Notes", b.CreditNotes);
            AddTotalsRow(summaryRows, b.BranchName, b.Gstin, "Net Outward Tax", b.NetOutwardTax);
            AddTotalsRow(summaryRows, b.BranchName, b.Gstin, "Debit Notes (Purchase Returns)", b.DebitNotes);
        }
        if (report.ExemptBillOfSupplyTotal != 0m)
        {
            AddTotalsRow(
                summaryRows,
                "CONSOLIDATED",
                "",
                "Exempt Bill of Supply",
                new GstTaxTotalsDto(report.ExemptBillOfSupplyTotal, 0m, 0m, 0m, 0m, report.ExemptBillOfSupplyTotal));
        }
        AddTotalsRow(summaryRows, "CONSOLIDATED", "", "Net Outward Tax", report.NetOutwardTax);

        var hsnRows = new List<IReadOnlyList<OpeningBalanceXlsxCodec.CellSpec>>();
        foreach (var h in report.HsnSummary)
        {
            hsnRows.Add(new[]
            {
                Txt(h.Hsn), Num(h.GstRate), Num(h.Qty),
                Num(h.TaxableValue), Num(h.Cgst), Num(h.Sgst), Num(h.Igst), Num(h.TotalValue)
            });
        }

        return OpeningBalanceXlsxCodec.WriteWorkbookTyped(new[]
        {
            new OpeningBalanceXlsxCodec.TypedSheetSpec(
                "GST Summary",
                new[] { "Branch", "GSTIN", "Section", "Taxable", "CGST", "SGST", "IGST", "Total GST", "Gross Total" },
                summaryRows),
            new OpeningBalanceXlsxCodec.TypedSheetSpec(
                "HSN Summary",
                new[] { "HSN", "GST Rate %", "Net Qty", "Taxable", "CGST", "SGST", "IGST", "Total Value" },
                hsnRows)
        });
    }

    private static void AppendBranchRow(StringBuilder sb, string section, string branchName, string gstin, GstTaxTotalsDto t, string notice)
    {
        sb.AppendLine(string.Join(",",
            section,
            ReportAggregationHelpers.EscapeCsvText(branchName),
            ReportAggregationHelpers.EscapeCsvText(gstin),
            "", "", "",
            ReportAggregationHelpers.FormatCsvDecimal(t.TaxableValue),
            ReportAggregationHelpers.FormatCsvDecimal(t.Cgst),
            ReportAggregationHelpers.FormatCsvDecimal(t.Sgst),
            ReportAggregationHelpers.FormatCsvDecimal(t.Igst),
            ReportAggregationHelpers.FormatCsvDecimal(t.TotalGst),
            ReportAggregationHelpers.FormatCsvDecimal(t.GrossTotal),
            ReportAggregationHelpers.EscapeCsvText(notice)));
    }

    private static void AddTotalsRow(
        List<IReadOnlyList<OpeningBalanceXlsxCodec.CellSpec>> rows,
        string branch,
        string gstin,
        string section,
        GstTaxTotalsDto t)
        => rows.Add(new[]
        {
            OpeningBalanceXlsxCodec.CellSpec.FromText(branch),
            OpeningBalanceXlsxCodec.CellSpec.FromText(gstin),
            OpeningBalanceXlsxCodec.CellSpec.FromText(section),
            OpeningBalanceXlsxCodec.CellSpec.FromDecimal(t.TaxableValue),
            OpeningBalanceXlsxCodec.CellSpec.FromDecimal(t.Cgst),
            OpeningBalanceXlsxCodec.CellSpec.FromDecimal(t.Sgst),
            OpeningBalanceXlsxCodec.CellSpec.FromDecimal(t.Igst),
            OpeningBalanceXlsxCodec.CellSpec.FromDecimal(t.TotalGst),
            OpeningBalanceXlsxCodec.CellSpec.FromDecimal(t.GrossTotal)
        });
}
