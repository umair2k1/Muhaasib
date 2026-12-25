using Muhaasib.Domain.Common;
using Muhaasib.Domain.Inventory;

namespace Muhaasib.Application.Inventory.StockCounts;

public record StockCountLineDto(
    Guid Id,
    Guid ProductId,
    Guid? ProductVariantId,
    string ProductName,
    string? VariantName,
    decimal SystemQty,
    decimal CountedQty,
    decimal VarianceQty,
    decimal UnitCost,
    decimal VarianceValue,
    string? Notes);

public record StockCountVarianceSummaryDto(
    int TotalLines,
    int MatchedLines,
    int SurplusLines,
    int ShortageLines,
    decimal TotalSurplusQty,
    decimal TotalShortageQty,
    decimal NetVarianceQty,
    decimal TotalVarianceValue);

public record StockCountSessionDto(
    Guid Id,
    Guid BranchId,
    string CountNumber,
    string Status,
    string? Notes,
    DateTimeOffset CreatedAt,
    Guid CreatedBy,
    DateTimeOffset? ReconciledAt,
    Guid? ReconciledBy,
    DateTimeOffset? CancelledAt,
    Guid? CancelledBy,
    string? CancelReason,
    StockCountVarianceSummaryDto Summary,
    IReadOnlyList<StockCountLineDto> Lines);

public record StockCountSummaryDto(
    Guid Id,
    Guid BranchId,
    string CountNumber,
    string Status,
    string? Notes,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ReconciledAt,
    DateTimeOffset? CancelledAt,
    int TotalLines,
    int VarianceLines,
    decimal NetVarianceQty,
    decimal TotalVarianceValue);

internal static class StockCountProjection
{
    public static StockCountVarianceSummaryDto ComputeSummary(IReadOnlyList<StockCountLine> lines)
    {
        var matched = 0;
        var surplusLines = 0;
        var shortageLines = 0;
        decimal totalSurplusQty = 0m;
        decimal totalShortageQty = 0m;
        var totalVarianceValue = 0m;

        foreach (var line in lines)
        {
            var v = line.VarianceQty;
            if (v == 0) matched++;
            else if (v > 0)
            {
                surplusLines++;
                totalSurplusQty += v;
            }
            else
            {
                shortageLines++;
                totalShortageQty += v;
            }

            totalVarianceValue += line.VarianceValue;
        }

        return new StockCountVarianceSummaryDto(
            TotalLines: lines.Count,
            MatchedLines: matched,
            SurplusLines: surplusLines,
            ShortageLines: shortageLines,
            TotalSurplusQty: totalSurplusQty,
            TotalShortageQty: totalShortageQty,
            NetVarianceQty: totalSurplusQty + totalShortageQty,
            TotalVarianceValue: Money.Round2(totalVarianceValue));
    }
}
