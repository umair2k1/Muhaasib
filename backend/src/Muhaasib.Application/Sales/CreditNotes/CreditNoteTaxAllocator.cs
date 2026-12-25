using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Sales.CreditNotes;

/// <summary>
/// Builds immutable linked CreditNote aggregates from original sale lines so RefundSaleHandler,
/// ExchangeSaleHandler, and CreateCreditNoteHandler share exact GST reconciliation and numbering.
/// </summary>
public static class CreditNoteTaxAllocator
{
    public sealed record TaxLineBreakdown(
        SaleItem SaleItem,
        decimal Taxable,
        decimal Cgst,
        decimal Sgst,
        decimal Igst,
        decimal LineTotal,
        bool IsDamaged);

    public static async Task<CreditNote> IssueLinkedCreditNoteAsync(
        IAppDbContext db,
        IInvoiceSequenceAllocator sequenceAllocator,
        Guid tenantId,
        Guid branchId,
        Sale originalSale,
        IReadOnlyList<SaleItem> returnedLines,
        IReadOnlySet<Guid> damagedItemIds,
        decimal totalRefundAmount,
        string reason,
        Guid actorUserId,
        DateOnly businessDate,
        DateTimeOffset now,
        CancellationToken ct,
        Guid? saleExchangeId = null,
        string? deviceId = null,
        string? operationId = null)
    {
        var branch = await db.Set<Branch>()
            .AsNoTracking()
            .Where(b => b.Id == branchId)
            .Select(b => new { b.Code, b.Gstin })
            .FirstOrDefaultAsync(ct)
            ?? throw new DomainException("branch_not_found", "Branch not found.");

        var fyLabel = InvoiceNumberFormatter.FinancialYearLabel(businessDate);
        var seriesKey = InvoiceNumberFormatter.SeriesKeyFor(DocumentSeriesCodes.CreditNote, fyLabel);
        var seq = await sequenceAllocator.AllocateNextAsync(tenantId, branchId, seriesKey, ct);
        var creditNoteNumber = InvoiceNumberFormatter.FormatDocumentNumber(
            branch.Code, DocumentSeriesCodes.CreditNote, fyLabel, seq);

        var roundedTotal = Money.Round2(totalRefundAmount);
        var lineWeights = returnedLines
            .Select(l => Math.Max(0m, l.Taxable + l.Cgst + l.Sgst + l.Igst))
            .ToArray();
        var totalWeight = lineWeights.Sum();

        // Allocate totalRefundAmount across returned lines in integer paise so sums are exact and non-negative.
        var allocatedLineTotals = AllocatePaiseShares(roundedTotal, lineWeights);
        var breakdowns = new List<TaxLineBreakdown>(returnedLines.Count);

        var (_, resolvedInterState) = Muhaasib.Domain.Tax.GstSupplyContext.Resolve(
            branch.Gstin, originalSale.CustomerGstin, originalSale.PlaceOfSupplyStateCode);
        var isInterState = originalSale.TotalIgst > 0m
            || returnedLines.Any(l => l.Igst > 0m)
            || resolvedInterState;
        for (var i = 0; i < returnedLines.Count; i++)
        {
            var item = returnedLines[i];
            var lineTotal = allocatedLineTotals[i];
            var itemGross = item.Taxable + item.Cgst + item.Sgst + item.Igst;

            decimal taxable;
            decimal cgst;
            decimal sgst;
            decimal igst;

            if (lineTotal <= 0m)
            {
                taxable = 0m;
                cgst = 0m;
                sgst = 0m;
                igst = 0m;
            }
            else if (itemGross > 0m)
            {
                var scale = lineTotal / itemGross;
                taxable = Money.Round2(item.Taxable * scale);
                cgst = Money.Round2(item.Cgst * scale);
                sgst = Money.Round2(item.Sgst * scale);
                igst = Money.Round2(item.Igst * scale);

                // Reconcile rounding paise onto taxable base (or tax component if taxable is zero).
                var diff = Money.Round2(lineTotal - (taxable + cgst + sgst + igst));
                if (diff != 0m)
                {
                    if (taxable + diff >= 0m)
                    {
                        taxable = Money.Round2(taxable + diff);
                    }
                    else if (igst + diff >= 0m)
                    {
                        igst = Money.Round2(igst + diff);
                    }
                    else if (cgst + diff >= 0m)
                    {
                        cgst = Money.Round2(cgst + diff);
                    }
                    else
                    {
                        sgst = Math.Max(0m, Money.Round2(sgst + diff));
                    }
                }
            }
            else
            {
                taxable = lineTotal;
                cgst = 0m;
                sgst = 0m;
                igst = 0m;
            }

            breakdowns.Add(new TaxLineBreakdown(
                item, taxable, cgst, sgst, igst, lineTotal, damagedItemIds.Contains(item.Id)));
        }

        // Guarantee totalWeight == 0 edge case still reconciles header sum cleanly.
        _ = totalWeight;
        var totalTaxable = Money.Round2(breakdowns.Sum(b => b.Taxable));
        var totalCgst = Money.Round2(breakdowns.Sum(b => b.Cgst));
        var totalSgst = Money.Round2(breakdowns.Sum(b => b.Sgst));
        var totalIgst = Money.Round2(breakdowns.Sum(b => b.Igst));

        var creditNote = CreditNote.Create(
            tenantId,
            branchId,
            creditNoteNumber,
            businessDate,
            originalSale.Id,
            originalSale.InvoiceNumber,
            saleExchangeId,
            originalSale.CustomerId,
            originalSale.CustomerName,
            originalSale.CustomerGstin,
            originalSale.PlaceOfSupplyStateCode,
            isInterState,
            isNoBillReturn: false,
            noBillApprovalRequestId: null,
            evidenceNotes: null,
            reason: reason,
            totalTaxable: totalTaxable,
            totalCgst: totalCgst,
            totalSgst: totalSgst,
            totalIgst: totalIgst,
            grandTotal: roundedTotal,
            createdBy: actorUserId,
            createdAt: now,
            deviceId: deviceId,
            operationId: operationId);

        await db.Set<CreditNote>().AddAsync(creditNote, ct);

        foreach (var b in breakdowns)
        {
            var cnItem = CreditNoteItem.Create(
                tenantId,
                creditNote.Id,
                b.SaleItem.Id,
                b.SaleItem.ProductId,
                b.SaleItem.ProductVariantId,
                b.SaleItem.ItemName,
                b.SaleItem.Category,
                b.SaleItem.HsnSnapshot,
                b.SaleItem.GstRateSnapshot,
                b.SaleItem.Qty,
                b.SaleItem.Qty > 0 ? Money.Round2(b.LineTotal / b.SaleItem.Qty) : b.SaleItem.PricePerUnit,
                b.Taxable,
                b.Cgst,
                b.Sgst,
                b.Igst,
                b.LineTotal,
                b.IsDamaged,
                b.SaleItem.Imei);
            creditNote.AddItem(cnItem);
            await db.Set<CreditNoteItem>().AddAsync(cnItem, ct);
        }

        return creditNote;
    }

    public static decimal[] AllocatePaiseShares(decimal targetTotal, IReadOnlyList<decimal> weights)
    {
        var count = weights.Count;
        var shares = new decimal[count];
        if (count == 0 || targetTotal <= 0m)
        {
            return shares;
        }

        var totalWeight = weights.Where(w => w > 0m).Sum();
        var targetPaise = (long)Math.Round(targetTotal * 100m, MidpointRounding.AwayFromZero);

        if (totalWeight <= 0m)
        {
            // Equal distribution when gross weights are all zero.
            var baseEqual = targetPaise / count;
            var remEqual = targetPaise - (baseEqual * count);
            for (var i = 0; i < count; i++)
            {
                shares[i] = (baseEqual + (i < remEqual ? 1 : 0)) / 100m;
            }
            return shares;
        }

        var basePaise = new long[count];
        var fractions = new (int Index, decimal Fraction)[count];
        long assigned = 0;

        for (var i = 0; i < count; i++)
        {
            if (weights[i] <= 0m)
            {
                fractions[i] = (i, -1m);
                continue;
            }

            var exact = targetPaise * weights[i] / totalWeight;
            var floored = (long)Math.Floor(exact);
            basePaise[i] = floored;
            assigned += floored;
            fractions[i] = (i, exact - floored);
        }

        var leftover = targetPaise - assigned;
        if (leftover > 0)
        {
            var ordered = fractions
                .Where(f => f.Fraction >= 0m)
                .OrderByDescending(f => f.Fraction)
                .ThenBy(f => f.Index)
                .ToList();
            for (var i = 0; i < leftover && ordered.Count > 0; i++)
            {
                basePaise[ordered[i % ordered.Count].Index]++;
            }
        }

        for (var i = 0; i < count; i++)
        {
            shares[i] = basePaise[i] / 100m;
        }

        return shares;
    }
}
