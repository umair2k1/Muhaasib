using System.Globalization;
using System.Text;
using Muhaasib.Application.OpeningBalances;

namespace Muhaasib.Application.Reporting.StockAdjustments;

public static class StockAdjustmentsExportWriter
{
    public static string ToCsv(StockAdjustmentsReportDto report)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Stock Adjustments History Report,{report.From:yyyy-MM-dd},{report.To:yyyy-MM-dd}");
        sb.AppendLine();

        sb.AppendLine("Date,Branch,Product,Variant,Sku,MovementType,QtyDelta,UnitCost,ValueDelta,RefType,RefId,ReferenceLabel,Reason,UserName,DeviceId,OperationId");
        foreach (var e in report.Entries)
        {
            sb.AppendLine(string.Join(",",
                e.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                Esc(e.BranchName),
                Esc(e.ProductName),
                Esc(e.VariantName ?? ""),
                Esc(e.Sku ?? ""),
                Esc(e.MovementType),
                e.QtyDelta.ToString(CultureInfo.InvariantCulture),
                Fmt(e.UnitCost),
                Fmt(e.ValueDelta),
                Esc(e.RefType),
                Esc(e.RefId),
                Esc(e.ReferenceLabel ?? ""),
                Esc(e.Reason ?? ""),
                Esc(e.CreatedByName ?? ""),
                Esc(e.DeviceId ?? ""),
                Esc(e.OperationId ?? "")));
        }

        sb.AppendLine();
        sb.AppendLine("MovementType,Count,QtyAdded,QtyRemoved,NetQtyDelta,NetValueDelta");
        foreach (var t in report.ByMovementType)
        {
            sb.AppendLine(string.Join(",",
                Esc(t.MovementType),
                t.Count.ToString(CultureInfo.InvariantCulture),
                t.QtyAdded.ToString(CultureInfo.InvariantCulture),
                t.QtyRemoved.ToString(CultureInfo.InvariantCulture),
                t.NetQtyDelta.ToString(CultureInfo.InvariantCulture),
                Fmt(t.NetValueDelta)));
        }

        return sb.ToString();
    }

    public static byte[] ToXlsx(StockAdjustmentsReportDto report)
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
                    new[] { Txt("Total Movements"), Int(report.TotalMovements) },
                    new[] { Txt("Total Qty Added"), Num(report.TotalQtyAdded) },
                    new[] { Txt("Total Qty Removed"), Num(report.TotalQtyRemoved) },
                    new[] { Txt("Net Qty Delta"), Num(report.NetQtyDelta) },
                    new[] { Txt("Net Value Delta"), Num(report.NetValueDelta) }
                }),
            new(
                "By Type",
                new[] { "MovementType", "Count", "QtyAdded", "QtyRemoved", "NetQtyDelta", "NetValueDelta" },
                report.ByMovementType.Select(t => (IReadOnlyList<OpeningBalanceXlsxCodec.CellSpec>)new[]
                {
                    Txt(t.MovementType), Int(t.Count), Num(t.QtyAdded), Num(t.QtyRemoved), Num(t.NetQtyDelta), Num(t.NetValueDelta)
                }).ToList()),
            new(
                "By Branch",
                new[] { "Branch", "Count", "QtyAdded", "QtyRemoved", "NetQtyDelta", "NetValueDelta" },
                report.ByBranch.Select(b => (IReadOnlyList<OpeningBalanceXlsxCodec.CellSpec>)new[]
                {
                    Txt(b.BranchName), Int(b.Count), Num(b.QtyAdded), Num(b.QtyRemoved), Num(b.NetQtyDelta), Num(b.NetValueDelta)
                }).ToList()),
            new(
                "Adjustments",
                new[] { "Date", "Branch", "Product", "Variant", "Sku", "MovementType", "QtyDelta", "UnitCost", "ValueDelta", "RefType", "RefId", "ReferenceLabel", "Reason", "UserName", "DeviceId", "OperationId" },
                report.Entries.Select(e => (IReadOnlyList<OpeningBalanceXlsxCodec.CellSpec>)new[]
                {
                    Txt(e.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                    Txt(e.BranchName), Txt(e.ProductName), Txt(e.VariantName ?? ""), Txt(e.Sku ?? ""),
                    Txt(e.MovementType), Num(e.QtyDelta), Num(e.UnitCost), Num(e.ValueDelta),
                    Txt(e.RefType), Txt(e.RefId), Txt(e.ReferenceLabel ?? ""), Txt(e.Reason ?? ""),
                    Txt(e.CreatedByName ?? ""), Txt(e.DeviceId ?? ""), Txt(e.OperationId ?? "")
                }).ToList())
        };

        return OpeningBalanceXlsxCodec.WriteWorkbookTyped(sheets);
    }

    private static string Esc(string? value) => ReportAggregationHelpers.EscapeCsvText(value);
    private static string Fmt(decimal value) => ReportAggregationHelpers.FormatCsvDecimal(value);
}
