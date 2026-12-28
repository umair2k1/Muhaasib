using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Suppliers;

namespace Muhaasib.Application.Reporting.GstSummary;

/// <summary>
/// Period and shop GST summary splitting CGST, SGST, and IGST across completed sales
/// (TaxInvoice, CashMemo, exempt BillOfSupply), Credit Notes, Debit Notes, and HSN summary (§6.3, §14.2).
/// Draft output pending formal CA/GST practitioner review before statutory filing (O-02).
/// </summary>
public record GetGstSummaryReportQuery(
    DateOnly From,
    DateOnly To,
    Guid[]? BranchIds = null)
    : IRequest<GstSummaryReportDto>, IReportingRequest;

public sealed class GetGstSummaryReportValidator : AbstractValidator<GetGstSummaryReportQuery>
{
    public GetGstSummaryReportValidator()
    {
        RuleFor(x => x.From)
            .LessThanOrEqualTo(x => x.To)
            .WithMessage("Start date must be on or before end date.");
        RuleFor(x => x.To)
            .LessThan(DateOnly.MaxValue)
            .WithMessage("End date must be earlier than 9999-12-31.");
        RuleFor(x => x)
            .Must(x => x.To.DayNumber - x.From.DayNumber < ReportAggregationHelpers.MaxRangeDays)
            .When(x => x.From <= x.To)
            .WithMessage($"Date range cannot exceed {ReportAggregationHelpers.MaxRangeDays} days.");
    }
}

public record GstTaxTotalsDto(
    decimal TaxableValue,
    decimal Cgst,
    decimal Sgst,
    decimal Igst,
    decimal TotalGst,
    decimal GrossTotal);

public record GstHsnSummaryRowDto(
    string Hsn,
    decimal GstRate,
    decimal Qty,
    decimal TaxableValue,
    decimal Cgst,
    decimal Sgst,
    decimal Igst,
    decimal TotalValue);

public record BranchGstSummaryDto(
    Guid BranchId,
    string BranchName,
    string Gstin,
    int SalesInvoiceCount,
    int BillOfSupplyCount,
    int CreditNoteCount,
    int DebitNoteCount,
    GstTaxTotalsDto OutwardTaxableSupplies,
    decimal ExemptBillOfSupplyTotal,
    GstTaxTotalsDto CreditNotes,
    GstTaxTotalsDto NetOutwardTax,
    GstTaxTotalsDto DebitNotes);

public record GstSummaryReportDto(
    DateOnly From,
    DateOnly To,
    bool IsDraftPendingCaReview,
    string ComplianceNotice,
    GstTaxTotalsDto OutwardTaxableSupplies,
    decimal ExemptBillOfSupplyTotal,
    GstTaxTotalsDto CreditNotes,
    GstTaxTotalsDto NetOutwardTax,
    GstTaxTotalsDto DebitNotes,
    IReadOnlyList<BranchGstSummaryDto> ByBranch,
    IReadOnlyList<GstHsnSummaryRowDto> HsnSummary);

public sealed class GetGstSummaryReportHandler : IRequestHandler<GetGstSummaryReportQuery, GstSummaryReportDto>
{
    public const string DraftComplianceNotice =
        "DRAFT — interim engineering default (O-01/O-02). Verify GST rates, rounding, IGST treatment, and GSTR-1 mapping with a CA/GST practitioner before statutory filing.";

    private readonly IReportingDbContext _db;
    private readonly IAccessScope _scope;

    public GetGstSummaryReportHandler(IReportingDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<GstSummaryReportDto> Handle(GetGstSummaryReportQuery request, CancellationToken ct)
    {
        if (!_scope.IsAuthenticated)
            throw new DomainException("unauthenticated", "Authentication is required.");

        if (!await ReportAggregationHelpers.HasLiveOwnerOrPermissionAsync(
                _db, _scope.TenantId, _scope.UserId, PermissionCatalog.ReportsProfitView, ct))
        {
            throw new DomainException("forbidden", "GST summary report requires Owner access or reports:profit:view permission.");
        }

        var tz = await ReportAggregationHelpers.ResolveTenantTimeZoneAsync(_db, _scope.TenantId, ct);
        var (startUtc, endUtc) = ReportAggregationHelpers.GetUtcDateRange(request.From, request.To, tz);

        var branches = await _db.Set<Muhaasib.Domain.Tenancy.Branch>().AsNoTracking()
            .Where(b => b.TenantId == _scope.TenantId)
            .ToListAsync(ct);

        if (!_scope.AllBranches)
        {
            branches = branches.Where(b => _scope.BranchIds.Contains(b.Id)).ToList();
        }
        if (request.BranchIds is { Length: > 0 })
        {
            var reqSet = request.BranchIds.ToHashSet();
            branches = branches.Where(b => reqSet.Contains(b.Id)).ToList();
        }
        branches = branches.OrderBy(b => b.Name).ThenBy(b => b.Id).ToList();
        var branchIds = branches.Select(b => b.Id).ToHashSet();

        // Load Credit Notes issued in [From, To] (deducted in this period).
        var creditNotes = branchIds.Count == 0
            ? new List<CreditNote>()
            : await _db.Set<CreditNote>().AsNoTracking()
                .Where(cn => cn.CreditNoteDate >= request.From
                          && cn.CreditNoteDate <= request.To
                          && branchIds.Contains(cn.BranchId))
                .ToListAsync(ct);

        var creditNoteIds = creditNotes.Select(cn => cn.Id).ToList();

        // Any Refunded sale that has ANY linked Credit Note (in this period or a later period)
        // stays in its invoice period's gross outward supplies so cross-period returns reconcile cleanly.
        var candidateSales = branchIds.Count == 0
            ? new List<Sale>()
            : await _db.Set<Sale>().AsNoTracking()
                .Where(s => InvoiceType.CompletedSaleTypes.Contains(s.InvoiceType)
                         && (s.Status == SaleStatus.Active || s.Status == SaleStatus.Refunded)
                         && s.SaleDate >= startUtc
                         && s.SaleDate < endUtc
                         && branchIds.Contains(s.BranchId))
                .ToListAsync(ct);

        var refundedCandidateIds = candidateSales
            .Where(s => s.Status == SaleStatus.Refunded)
            .Select(s => s.Id)
            .ToList();
        var saleIdsWithAnyCreditNote = refundedCandidateIds.Count == 0
            ? new HashSet<Guid>()
            : (await _db.Set<CreditNote>().AsNoTracking()
                .Where(cn => cn.OriginalSaleId.HasValue && refundedCandidateIds.Contains(cn.OriginalSaleId.Value))
                .Select(cn => cn.OriginalSaleId!.Value)
                .Distinct()
                .ToListAsync(ct)).ToHashSet();

        // Voided sales, Estimates, Quotations, DeliveryChallans, and legacy CreditNote-less Refunded rows stay excluded.
        var sales = candidateSales
            .Where(s => s.Status == SaleStatus.Active || saleIdsWithAnyCreditNote.Contains(s.Id))
            .ToList();

        var saleIds = sales.Select(s => s.Id).ToList();
        var saleLines = saleIds.Count == 0
            ? new List<SaleItem>()
            : await _db.Set<SaleItem>().AsNoTracking()
                .Where(si => saleIds.Contains(si.SaleId) && !si.IsGift)
                .ToListAsync(ct);

        var creditNoteLines = creditNoteIds.Count == 0
            ? new List<CreditNoteItem>()
            : await _db.Set<CreditNoteItem>().AsNoTracking()
                .Where(i => creditNoteIds.Contains(i.CreditNoteId))
                .ToListAsync(ct);

        // Identify credit notes linked to exempt BillOfSupply sales so they deduct from
        // ExemptBillOfSupplyTotal instead of distorting taxable NetOutwardTax.
        var cnOriginalSaleIds = creditNotes
            .Where(cn => cn.OriginalSaleId.HasValue)
            .Select(cn => cn.OriginalSaleId!.Value)
            .Distinct()
            .ToList();
        var originalSaleTypes = cnOriginalSaleIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await _db.Set<Sale>().AsNoTracking()
                .Where(s => cnOriginalSaleIds.Contains(s.Id))
                .ToDictionaryAsync(s => s.Id, s => s.InvoiceType, ct);
        var exemptCreditNoteIds = creditNotes
            .Where(cn => cn.OriginalSaleId.HasValue
                      && originalSaleTypes.TryGetValue(cn.OriginalSaleId.Value, out var t)
                      && t == InvoiceType.BillOfSupply)
            .Select(cn => cn.Id)
            .ToHashSet();

        var cnOriginalSaleItemIds = creditNoteLines
            .Where(i => i.OriginalSaleItemId.HasValue)
            .Select(i => i.OriginalSaleItemId!.Value)
            .Distinct()
            .ToList();
        var originalSaleItemGrossById = cnOriginalSaleItemIds.Count == 0
            ? new Dictionary<Guid, decimal>()
            : await _db.Set<SaleItem>().AsNoTracking()
                .Where(si => cnOriginalSaleItemIds.Contains(si.Id))
                .ToDictionaryAsync(si => si.Id, si => si.Taxable + si.Cgst + si.Sgst + si.Igst, ct);

        var debitNotes = branchIds.Count == 0
            ? new List<DebitNote>()
            : await _db.Set<DebitNote>().AsNoTracking()
                .Where(dn => dn.DebitNoteDate >= request.From
                          && dn.DebitNoteDate <= request.To
                          && branchIds.Contains(dn.BranchId))
                .ToListAsync(ct);

        var byBranch = new List<BranchGstSummaryDto>(branches.Count);
        foreach (var branch in branches)
        {
            var bSales = sales.Where(s => s.BranchId == branch.Id).ToList();
            var bTaxableSales = bSales.Where(s => s.InvoiceType != InvoiceType.BillOfSupply).ToList();
            var bBillsOfSupply = bSales.Where(s => s.InvoiceType == InvoiceType.BillOfSupply).ToList();
            var bAllCreditNotes = creditNotes.Where(cn => cn.BranchId == branch.Id).ToList();
            var bCreditNotes = bAllCreditNotes.Where(cn => !exemptCreditNoteIds.Contains(cn.Id)).ToList();
            var bExemptCreditNotes = bAllCreditNotes.Where(cn => exemptCreditNoteIds.Contains(cn.Id)).ToList();
            var bDebitNotes = debitNotes.Where(dn => dn.BranchId == branch.Id).ToList();

            var outward = BuildTotals(
                bTaxableSales.Sum(s => s.TotalTaxable),
                bTaxableSales.Sum(s => s.TotalCgst),
                bTaxableSales.Sum(s => s.TotalSgst),
                bTaxableSales.Sum(s => s.TotalIgst),
                bTaxableSales.Sum(s => s.GrandTotal));
            var cnTotals = BuildTotals(
                bCreditNotes.Sum(c => c.TotalTaxable),
                bCreditNotes.Sum(c => c.TotalCgst),
                bCreditNotes.Sum(c => c.TotalSgst),
                bCreditNotes.Sum(c => c.TotalIgst),
                bCreditNotes.Sum(c => c.GrandTotal));
            var netOutward = BuildTotals(
                outward.TaxableValue - cnTotals.TaxableValue,
                outward.Cgst - cnTotals.Cgst,
                outward.Sgst - cnTotals.Sgst,
                outward.Igst - cnTotals.Igst,
                outward.GrossTotal - cnTotals.GrossTotal);
            var dnTotals = BuildTotals(
                bDebitNotes.Sum(d => d.TotalTaxable),
                bDebitNotes.Sum(d => d.TotalCgst),
                bDebitNotes.Sum(d => d.TotalSgst),
                bDebitNotes.Sum(d => d.TotalIgst),
                bDebitNotes.Sum(d => d.GrandTotal));
            var exemptTotal = Money.Round2(
                bBillsOfSupply.Sum(b => b.GrandTotal) - bExemptCreditNotes.Sum(c => c.GrandTotal));

            var gstin = string.IsNullOrWhiteSpace(branch.Gstin) ? "UNREGISTERED" : branch.Gstin.Trim();
            byBranch.Add(new BranchGstSummaryDto(
                branch.Id,
                branch.Name,
                gstin,
                bTaxableSales.Count,
                bBillsOfSupply.Count,
                bCreditNotes.Count,
                bDebitNotes.Count,
                outward,
                exemptTotal,
                cnTotals,
                netOutward,
                dnTotals));
        }

        // HSN summary: post-discount taxable outward sale lines minus taxable credit note lines (grouped by HSN + GST rate).
        var hsnBuckets = new Dictionary<(string Hsn, decimal Rate), (decimal Qty, decimal Taxable, decimal Cgst, decimal Sgst, decimal Igst, decimal Total)>();
        var taxableSaleIds = sales.Where(s => s.InvoiceType != InvoiceType.BillOfSupply).Select(s => s.Id).ToHashSet();
        var saleLinesBySaleId = saleLines
            .Where(l => taxableSaleIds.Contains(l.SaleId))
            .GroupBy(l => l.SaleId)
            .ToDictionary(g => g.Key, g => g.ToList());

        foreach (var sale in sales.Where(s => s.InvoiceType != InvoiceType.BillOfSupply))
        {
            if (!saleLinesBySaleId.TryGetValue(sale.Id, out var sLines) || sLines.Count == 0)
                continue;

            var grossWeights = sLines.Select(l => Math.Max(0m, l.Taxable + l.Cgst + l.Sgst + l.Igst)).ToArray();
            var taxableShares = ReportAggregationHelpers.AllocateNonNegativeShares(Math.Max(0m, sale.TotalTaxable), grossWeights);
            var cgstShares = ReportAggregationHelpers.AllocateNonNegativeShares(Math.Max(0m, sale.TotalCgst), sLines.Select(l => Math.Max(0m, l.Cgst)).ToArray());
            var sgstShares = ReportAggregationHelpers.AllocateNonNegativeShares(Math.Max(0m, sale.TotalSgst), sLines.Select(l => Math.Max(0m, l.Sgst)).ToArray());
            var igstShares = ReportAggregationHelpers.AllocateNonNegativeShares(Math.Max(0m, sale.TotalIgst), sLines.Select(l => Math.Max(0m, l.Igst)).ToArray());
            var totalShares = ReportAggregationHelpers.AllocateNonNegativeShares(Math.Max(0m, sale.GrandTotal), grossWeights);

            for (var i = 0; i < sLines.Count; i++)
            {
                var line = sLines[i];
                var key = (string.IsNullOrWhiteSpace(line.HsnSnapshot) ? "UNSPECIFIED" : line.HsnSnapshot.Trim(), line.GstRateSnapshot);
                var curr = hsnBuckets.GetValueOrDefault(key);
                hsnBuckets[key] = (
                    curr.Qty + line.Qty,
                    curr.Taxable + taxableShares[i],
                    curr.Cgst + cgstShares[i],
                    curr.Sgst + sgstShares[i],
                    curr.Igst + igstShares[i],
                    curr.Total + totalShares[i]);
            }
        }
        foreach (var line in creditNoteLines.Where(i => !exemptCreditNoteIds.Contains(i.CreditNoteId)))
        {
            var key = (string.IsNullOrWhiteSpace(line.HsnSnapshot) ? "UNSPECIFIED" : line.HsnSnapshot.Trim(), line.GstRate);
            var curr = hsnBuckets.GetValueOrDefault(key);
            // Only subtract Qty when the credit note represents a no-bill return or full-value line return,
            // so partial-value price adjustments do not wipe out or invert HSN quantities.
            var qtyDelta = !line.OriginalSaleItemId.HasValue
                || !originalSaleItemGrossById.TryGetValue(line.OriginalSaleItemId.Value, out var origGross)
                || line.LineTotal >= origGross
                ? line.Qty
                : 0;
            hsnBuckets[key] = (
                curr.Qty - qtyDelta,
                curr.Taxable - line.Taxable,
                curr.Cgst - line.Cgst,
                curr.Sgst - line.Sgst,
                curr.Igst - line.Igst,
                curr.Total - line.LineTotal);
        }

        var hsnSummary = hsnBuckets
            .OrderBy(kv => kv.Key.Hsn)
            .ThenBy(kv => kv.Key.Rate)
            .Select(kv => new GstHsnSummaryRowDto(
                kv.Key.Hsn,
                kv.Key.Rate,
                kv.Value.Qty,
                Money.Round2(kv.Value.Taxable),
                Money.Round2(kv.Value.Cgst),
                Money.Round2(kv.Value.Sgst),
                Money.Round2(kv.Value.Igst),
                Money.Round2(kv.Value.Total)))
            .ToList();

        var totalOutward = SumTotals(byBranch.Select(b => b.OutwardTaxableSupplies));
        var totalCreditNotes = SumTotals(byBranch.Select(b => b.CreditNotes));
        var totalNetOutward = BuildTotals(
            totalOutward.TaxableValue - totalCreditNotes.TaxableValue,
            totalOutward.Cgst - totalCreditNotes.Cgst,
            totalOutward.Sgst - totalCreditNotes.Sgst,
            totalOutward.Igst - totalCreditNotes.Igst,
            totalOutward.GrossTotal - totalCreditNotes.GrossTotal);
        var totalDebitNotes = SumTotals(byBranch.Select(b => b.DebitNotes));

        return new GstSummaryReportDto(
            request.From,
            request.To,
            IsDraftPendingCaReview: true,
            ComplianceNotice: DraftComplianceNotice,
            totalOutward,
            Money.Round2(byBranch.Sum(b => b.ExemptBillOfSupplyTotal)),
            totalCreditNotes,
            totalNetOutward,
            totalDebitNotes,
            byBranch,
            hsnSummary);
    }

    private static GstTaxTotalsDto BuildTotals(decimal taxable, decimal cgst, decimal sgst, decimal igst, decimal gross)
    {
        var t = Money.Round2(taxable);
        var c = Money.Round2(cgst);
        var s = Money.Round2(sgst);
        var i = Money.Round2(igst);
        return new GstTaxTotalsDto(t, c, s, i, Money.Round2(c + s + i), Money.Round2(gross));
    }

    private static GstTaxTotalsDto SumTotals(IEnumerable<GstTaxTotalsDto> items)
    {
        decimal taxable = 0m, cgst = 0m, sgst = 0m, igst = 0m, gross = 0m;
        foreach (var item in items)
        {
            taxable += item.TaxableValue;
            cgst += item.Cgst;
            sgst += item.Sgst;
            igst += item.Igst;
            gross += item.GrossTotal;
        }
        return BuildTotals(taxable, cgst, sgst, igst, gross);
    }
}
