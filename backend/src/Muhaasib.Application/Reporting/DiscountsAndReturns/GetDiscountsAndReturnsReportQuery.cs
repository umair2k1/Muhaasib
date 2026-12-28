using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Suppliers;

namespace Muhaasib.Application.Reporting.DiscountsAndReturns;

/// <summary>
/// Discounts &amp; returns summary report (requirements §14.2) covering line/bill/savings discounts,
/// sales returns/credit notes (voids, refunds, exchange returns), and purchase returns/debit notes
/// by period and shop.
/// </summary>
public record GetDiscountsAndReturnsReportQuery(
    DateOnly From,
    DateOnly To,
    Guid[]? BranchIds = null)
    : IRequest<DiscountsAndReturnsReportDto>, IReportingRequest;

public class GetDiscountsAndReturnsReportValidator : AbstractValidator<GetDiscountsAndReturnsReportQuery>
{
    public GetDiscountsAndReturnsReportValidator()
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

public record DiscountSummaryDto(
    decimal LineDiscountTotal,
    decimal RegularBillDiscountTotal,
    decimal SavingsBenefitDiscountTotal,
    decimal BillDiscountTotal,
    decimal TotalDiscounts,
    int DiscountedInvoiceCount);

public record SalesReturnDetailDto(
    DateOnly Date,
    Guid BranchId,
    string BranchName,
    string ReturnType,
    string ReferenceId,
    string? CustomerName,
    decimal Amount,
    string Description);

public record PurchaseReturnDetailDto(
    DateOnly ReturnDate,
    Guid BranchId,
    string BranchName,
    string ReturnNumber,
    Guid SupplierId,
    string SupplierName,
    decimal TotalQty,
    decimal TotalAmount,
    string SettlementType,
    string? Reason);

public record BranchDiscountsAndReturnsDto(
    Guid BranchId,
    string BranchName,
    DiscountSummaryDto Discounts,
    int SalesReturnCount,
    decimal SalesReturnsTotal,
    int PurchaseReturnCount,
    decimal PurchaseReturnQty,
    decimal PurchaseReturnsTotal);

public record DiscountsAndReturnsReportDto(
    DateOnly From,
    DateOnly To,
    DiscountSummaryDto Discounts,
    int SalesReturnCount,
    decimal SalesReturnsTotal,
    decimal VoidReversalsTotal,
    decimal RefundsTotal,
    decimal ExchangeReturnsTotal,
    int PurchaseReturnCount,
    decimal PurchaseReturnQty,
    decimal PurchaseReturnsTotal,
    IReadOnlyList<BranchDiscountsAndReturnsDto> ByBranch,
    IReadOnlyList<SalesReturnDetailDto> SalesReturns,
    IReadOnlyList<PurchaseReturnDetailDto> PurchaseReturns);

public class GetDiscountsAndReturnsReportHandler
    : IRequestHandler<GetDiscountsAndReturnsReportQuery, DiscountsAndReturnsReportDto>
{
    private readonly IReportingDbContext _db;
    private readonly IAccessScope _scope;

    public GetDiscountsAndReturnsReportHandler(IReportingDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<DiscountsAndReturnsReportDto> Handle(GetDiscountsAndReturnsReportQuery request, CancellationToken ct)
    {
        if (!_scope.IsAuthenticated)
            throw new DomainException("unauthenticated", "Authentication is required.");

        if (!await ReportAggregationHelpers.HasLiveOwnerOrPermissionAsync(
                _db, _scope.TenantId, _scope.UserId, PermissionCatalog.ReportsProfitView, ct))
        {
            throw new DomainException("forbidden", "Discounts and returns report requires Owner access or reports:profit:view permission.");
        }

        var tz = await ReportAggregationHelpers.ResolveTenantTimeZoneAsync(_db, _scope.TenantId, ct);
        var (startUtc, endUtc) = ReportAggregationHelpers.GetUtcDateRange(request.From, request.To, tz);

        var branches = await ReportAggregationHelpers.ResolveAuthorizedBranchesAsync(_db, _scope, request.BranchIds, ct);
        var branchMap = branches.ToDictionary(b => b.Id, b => b.Name);
        var branchIds = branchMap.Keys.ToHashSet();

        // 1. Discounts on Active TaxInvoices in period (matches Daily/Monthly sales scope).
        var sales = branchIds.Count == 0
            ? new List<SaleDiscountRow>()
            : await _db.Set<Sale>().AsNoTracking()
                .Where(s => InvoiceType.CompletedSaleTypes.Contains(s.InvoiceType)
                         && s.Status == SaleStatus.Active
                         && s.SaleDate >= startUtc
                         && s.SaleDate < endUtc
                         && branchIds.Contains(s.BranchId))
                .Select(s => new SaleDiscountRow(s.Id, s.BranchId, s.Discount, s.SavingsBenefitDiscountAmount))
                .ToListAsync(ct);

        var saleIds = sales.Select(s => s.Id).ToList();
        var lineDiscountsBySaleId = saleIds.Count == 0
            ? new Dictionary<Guid, decimal>()
            : await _db.Set<SaleItem>().AsNoTracking()
                .Where(si => saleIds.Contains(si.SaleId) && si.DiscountAmount > 0m)
                .GroupBy(si => si.SaleId)
                .ToDictionaryAsync(g => g.Key, g => g.Sum(si => si.DiscountAmount), ct);

        // 2. Sales returns / voids / exchange returns (shared with Business Ledger & P&L).
        var reversalEntries = await ReportAggregationHelpers.LoadSalesReversalsAsync(
            _db, request.From, request.To, startUtc, endUtc, tz, branchIds, ct);

        var salesReturns = reversalEntries
            .OrderByDescending(e => e.Date)
            .ThenByDescending(e => e.OccurredAt)
            .Select(e => new SalesReturnDetailDto(
                Date: e.Date,
                BranchId: e.BranchId,
                BranchName: branchMap.GetValueOrDefault(e.BranchId, string.Empty),
                ReturnType: e.ReturnType,
                ReferenceId: e.ReferenceId,
                CustomerName: e.CustomerName,
                Amount: e.Amount,
                Description: e.Description))
            .ToList();

        // 3. Purchase returns / debit notes (`SupplierReturn`).
        var purchaseReturnRows = branchIds.Count == 0
            ? new List<PurchaseReturnRow>()
            : await (from sr in _db.Set<SupplierReturn>().AsNoTracking()
                     join sup in _db.Set<Supplier>().AsNoTracking() on sr.SupplierId equals sup.Id
                     where sr.ReturnDate >= request.From
                        && sr.ReturnDate <= request.To
                        && branchIds.Contains(sr.BranchId)
                     orderby sr.ReturnDate descending, sr.CreatedAt descending
                     select new PurchaseReturnRow(
                         sr.ReturnDate,
                         sr.BranchId,
                         sr.ReturnNumber,
                         sr.SupplierId,
                         sup.Name,
                         sr.TotalQty,
                         sr.TotalAmount,
                         sr.SettlementType,
                         sr.Reason))
                .ToListAsync(ct);

        var purchaseReturns = purchaseReturnRows
            .Select(pr => new PurchaseReturnDetailDto(
                pr.ReturnDate,
                pr.BranchId,
                branchMap.GetValueOrDefault(pr.BranchId, string.Empty),
                pr.ReturnNumber,
                pr.SupplierId,
                pr.SupplierName,
                pr.TotalQty,
                pr.TotalAmount,
                pr.SettlementType,
                pr.Reason))
            .ToList();

        // 4. Roll up per shop and consolidated.
        var salesByBranch = sales.GroupBy(s => s.BranchId).ToDictionary(g => g.Key, g => g.ToList());
        var salesReturnsByBranch = salesReturns.GroupBy(r => r.BranchId).ToDictionary(g => g.Key, g => g.ToList());
        var purchaseReturnsByBranch = purchaseReturns.GroupBy(r => r.BranchId).ToDictionary(g => g.Key, g => g.ToList());

        var byBranch = new List<BranchDiscountsAndReturnsDto>(branches.Count);
        foreach (var branch in branches)
        {
            var bSales = salesByBranch.GetValueOrDefault(branch.Id) ?? new List<SaleDiscountRow>();
            decimal lineDisc = 0m, regularBillDisc = 0m, savingsDisc = 0m;
            int discountedInvoices = 0;

            foreach (var s in bSales)
            {
                var ld = lineDiscountsBySaleId.GetValueOrDefault(s.Id);
                var sd = Math.Max(0m, s.SavingsBenefitDiscountAmount);
                var rd = Math.Max(0m, s.Discount - sd);
                lineDisc += ld;
                savingsDisc += sd;
                regularBillDisc += rd;
                if (ld > 0m || s.Discount > 0m)
                {
                    discountedInvoices++;
                }
            }

            var billDisc = regularBillDisc + savingsDisc;
            var discSummary = new DiscountSummaryDto(
                LineDiscountTotal: lineDisc,
                RegularBillDiscountTotal: regularBillDisc,
                SavingsBenefitDiscountTotal: savingsDisc,
                BillDiscountTotal: billDisc,
                TotalDiscounts: lineDisc + billDisc,
                DiscountedInvoiceCount: discountedInvoices);

            var bSalesReturns = salesReturnsByBranch.GetValueOrDefault(branch.Id) ?? new List<SalesReturnDetailDto>();
            var bPurchaseReturns = purchaseReturnsByBranch.GetValueOrDefault(branch.Id) ?? new List<PurchaseReturnDetailDto>();

            byBranch.Add(new BranchDiscountsAndReturnsDto(
                BranchId: branch.Id,
                BranchName: branch.Name,
                Discounts: discSummary,
                SalesReturnCount: bSalesReturns.Count,
                SalesReturnsTotal: bSalesReturns.Sum(r => r.Amount),
                PurchaseReturnCount: bPurchaseReturns.Count,
                PurchaseReturnQty: bPurchaseReturns.Sum(r => r.TotalQty),
                PurchaseReturnsTotal: bPurchaseReturns.Sum(r => r.TotalAmount)));
        }

        var consolidatedDiscounts = new DiscountSummaryDto(
            LineDiscountTotal: byBranch.Sum(b => b.Discounts.LineDiscountTotal),
            RegularBillDiscountTotal: byBranch.Sum(b => b.Discounts.RegularBillDiscountTotal),
            SavingsBenefitDiscountTotal: byBranch.Sum(b => b.Discounts.SavingsBenefitDiscountTotal),
            BillDiscountTotal: byBranch.Sum(b => b.Discounts.BillDiscountTotal),
            TotalDiscounts: byBranch.Sum(b => b.Discounts.TotalDiscounts),
            DiscountedInvoiceCount: byBranch.Sum(b => b.Discounts.DiscountedInvoiceCount));

        return new DiscountsAndReturnsReportDto(
            From: request.From,
            To: request.To,
            Discounts: consolidatedDiscounts,
            SalesReturnCount: salesReturns.Count,
            SalesReturnsTotal: salesReturns.Sum(r => r.Amount),
            VoidReversalsTotal: salesReturns.Where(r => r.ReturnType == "InvoiceVoid").Sum(r => r.Amount),
            RefundsTotal: salesReturns.Where(r => r.ReturnType == "Refund").Sum(r => r.Amount),
            ExchangeReturnsTotal: salesReturns.Where(r => r.ReturnType == "ExchangeReturn").Sum(r => r.Amount),
            PurchaseReturnCount: purchaseReturns.Count,
            PurchaseReturnQty: purchaseReturns.Sum(r => r.TotalQty),
            PurchaseReturnsTotal: purchaseReturns.Sum(r => r.TotalAmount),
            ByBranch: byBranch,
            SalesReturns: salesReturns,
            PurchaseReturns: purchaseReturns);
    }

    private sealed record SaleDiscountRow(Guid Id, Guid BranchId, decimal Discount, decimal SavingsBenefitDiscountAmount);
    private sealed record PurchaseReturnRow(DateOnly ReturnDate, Guid BranchId, string ReturnNumber, Guid SupplierId, string SupplierName, decimal TotalQty, decimal TotalAmount, string SettlementType, string? Reason);
}
