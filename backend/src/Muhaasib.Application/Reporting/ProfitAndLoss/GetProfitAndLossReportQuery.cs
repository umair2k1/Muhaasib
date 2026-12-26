using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Cash;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.FinanceOps;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Savings;
using Muhaasib.Domain.Suppliers;

namespace Muhaasib.Application.Reporting.ProfitAndLoss;

/// <summary>
/// Period Profit &amp; Loss (P&amp;L) summary (requirements §14.2) using pooled weighted-average cost,
/// selling prices, discounts, sales returns, purchase returns, and operating expenses.
/// Explicitly excludes customer savings deposits, employee advances/repayments, internal transfers,
/// and customer payment collections from profit calculations.
/// </summary>
public record GetProfitAndLossReportQuery(
    DateOnly From,
    DateOnly To,
    Guid[]? BranchIds = null)
    : IRequest<ProfitAndLossReportDto>, IReportingRequest;

public class GetProfitAndLossReportValidator : AbstractValidator<GetProfitAndLossReportQuery>
{
    public GetProfitAndLossReportValidator()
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

public record ExpenseCategoryLineDto(string Category, decimal Amount);

public record ProfitAndLossMetricsDto(
    decimal GrossSalesBeforeDiscounts,
    decimal LineDiscounts,
    decimal RegularBillDiscounts,
    decimal SavingsBenefitDiscounts,
    decimal TotalDiscounts,
    decimal GrossSalesRevenue,
    decimal SalesReturns,
    decimal NetSalesRevenue,
    decimal GrossCogs,
    decimal ReturnedSellableCogs,
    decimal ReturnedDamagedValue,
    decimal NetCogs,
    decimal PurchaseReturnsTotal,
    decimal PurchaseReturnsCostBasis,
    decimal PurchaseReturnVariance,
    decimal GrossProfit,
    decimal OperatingExpenses,
    decimal NetProfit);

public record ExcludedNonPnlItemsDto(
    decimal SavingsDeposits,
    decimal EmployeeAdvancesDisbursed,
    decimal EmployeeAdvancesRepaid,
    decimal InternalTransfers,
    decimal CustomerPaymentsReceived,
    decimal ManualUdhaariUnitemized = 0m,
    decimal ManualUdhaariCashGiven = 0m);

public record BranchProfitAndLossDto(
    Guid BranchId,
    string BranchName,
    ProfitAndLossMetricsDto Metrics);

public record ProfitAndLossReportDto(
    DateOnly From,
    DateOnly To,
    ProfitAndLossMetricsDto Summary,
    decimal UnassignedOperatingExpenses,
    IReadOnlyList<ExpenseCategoryLineDto> ExpensesByCategory,
    IReadOnlyList<BranchProfitAndLossDto> ByBranch,
    ExcludedNonPnlItemsDto ExcludedNonPnlItems);

public static class ProfitAndLossCalculator
{
    /// <summary>
    /// Computes P&amp;L metrics from already-scoped period inputs. Discounts are never double-subtracted:
    /// <c>GrossSalesBeforeDiscounts = GrossSalesRevenue + TotalDiscounts</c>.
    /// Savings deposits, advances, transfers, and cash collections are never passed into profit math.
    /// </summary>
    public static ProfitAndLossMetricsDto Compute(
        decimal grossSalesRevenueAfterDiscounts,
        decimal lineDiscounts,
        decimal regularBillDiscounts,
        decimal savingsBenefitDiscounts,
        decimal salesReturns,
        decimal grossCogs,
        decimal returnedSellableCogs,
        decimal returnedDamagedValue,
        decimal purchaseReturnsTotal,
        decimal purchaseReturnsCostBasis,
        decimal operatingExpenses)
    {
        var totalDiscounts = Money.Round2(lineDiscounts + regularBillDiscounts + savingsBenefitDiscounts);
        var grossSalesBeforeDiscounts = Money.Round2(grossSalesRevenueAfterDiscounts + totalDiscounts);
        var netSalesRevenue = Money.Round2(grossSalesRevenueAfterDiscounts - salesReturns);
        var netCogs = Money.Round2(grossCogs - returnedSellableCogs);
        var purchaseReturnVariance = Money.Round2(purchaseReturnsTotal - purchaseReturnsCostBasis);
        var grossProfit = Money.Round2(netSalesRevenue - netCogs + purchaseReturnVariance);
        var netProfit = Money.Round2(grossProfit - operatingExpenses);

        return new ProfitAndLossMetricsDto(
            GrossSalesBeforeDiscounts: grossSalesBeforeDiscounts,
            LineDiscounts: Money.Round2(lineDiscounts),
            RegularBillDiscounts: Money.Round2(regularBillDiscounts),
            SavingsBenefitDiscounts: Money.Round2(savingsBenefitDiscounts),
            TotalDiscounts: totalDiscounts,
            GrossSalesRevenue: Money.Round2(grossSalesRevenueAfterDiscounts),
            SalesReturns: Money.Round2(salesReturns),
            NetSalesRevenue: netSalesRevenue,
            GrossCogs: Money.Round2(grossCogs),
            ReturnedSellableCogs: Money.Round2(returnedSellableCogs),
            ReturnedDamagedValue: Money.Round2(returnedDamagedValue),
            NetCogs: netCogs,
            PurchaseReturnsTotal: Money.Round2(purchaseReturnsTotal),
            PurchaseReturnsCostBasis: Money.Round2(purchaseReturnsCostBasis),
            PurchaseReturnVariance: purchaseReturnVariance,
            GrossProfit: grossProfit,
            OperatingExpenses: Money.Round2(operatingExpenses),
            NetProfit: netProfit);
    }
}

public class GetProfitAndLossReportHandler : IRequestHandler<GetProfitAndLossReportQuery, ProfitAndLossReportDto>
{
    private readonly IReportingDbContext _db;
    private readonly IAccessScope _scope;

    public GetProfitAndLossReportHandler(IReportingDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<ProfitAndLossReportDto> Handle(GetProfitAndLossReportQuery request, CancellationToken ct)
    {
        if (!_scope.IsAuthenticated)
            throw new DomainException("unauthenticated", "Authentication is required.");

        var isLiveOwner = await _db.Set<UserRoleAssignment>().IgnoreQueryFilters().AsNoTracking()
            .Join(_db.Set<Role>().IgnoreQueryFilters().AsNoTracking(),
                ura => ura.RoleId,
                r => r.Id,
                (ura, r) => new { ura.UserId, r.TenantId, r.IsOwner })
            .AnyAsync(x => x.TenantId == _scope.TenantId && x.UserId == _scope.UserId && x.IsOwner, ct);

        var canViewProfit = isLiveOwner || await CashHelper.HasLiveOwnerOrPermissionAsync(
            _db, _scope.TenantId, _scope.UserId, PermissionCatalog.ReportsProfitView, ct);
        var canViewExpenses = isLiveOwner || await CashHelper.HasLiveOwnerOrPermissionAsync(
            _db, _scope.TenantId, _scope.UserId, PermissionCatalog.ExpensesManage, ct);

        if (!canViewProfit || !canViewExpenses)
        {
            throw new DomainException(
                "forbidden",
                "Profit & Loss report requires Owner access or both reports:profit:view and expenses:manage permissions.");
        }

        var tz = await ReportAggregationHelpers.ResolveTenantTimeZoneAsync(_db, _scope.TenantId, ct);
        var (startUtc, endUtc) = ReportAggregationHelpers.GetUtcDateRange(request.From, request.To, tz);
        var endExclusiveDate = request.To.AddDays(1);

        var explicitBranchFilter = request.BranchIds is { Length: > 0 };
        var includeUnassignedBranchRows = _scope.AllBranches && !explicitBranchFilter;

        var branches = await ReportAggregationHelpers.ResolveAuthorizedBranchesAsync(_db, _scope, request.BranchIds, ct);
        var branchIds = branches.Select(b => b.Id).ToHashSet();

        // 1. All posted TaxInvoices in period (matches CompleteBusinessLedger: reversals subtract separately on event date).
        var sales = branchIds.Count == 0
            ? new List<SaleHeaderRow>()
            : await _db.Set<Sale>().AsNoTracking()
                .Where(s => InvoiceType.CompletedSaleTypes.Contains(s.InvoiceType)
                         && s.SaleDate >= startUtc
                         && s.SaleDate < endUtc
                         && branchIds.Contains(s.BranchId))
                .Select(s => new SaleHeaderRow(s.Id, s.BranchId, s.SaleDate, s.GrandTotal, s.Discount, s.SavingsBenefitDiscountAmount))
                .ToListAsync(ct);

        var saleIds = sales.Select(s => s.Id).ToList();
        var saleDateById = sales.ToDictionary(s => s.Id, s => s.SaleDate);
        var saleLines = saleIds.Count == 0
            ? new List<SaleLineRow>()
            : await _db.Set<SaleItem>().AsNoTracking()
                .Where(si => saleIds.Contains(si.SaleId))
                .Select(si => new SaleLineRow(si.Id, si.SaleId, si.ProductId, si.ProductVariantId, si.Qty, si.IsGift, si.PurchasePriceSnapshot, si.DiscountAmount))
                .ToListAsync(ct);

        // Resolve null-snapshot costs strictly as of SaleDate (never using current live InventoryCostPool).
        var datedFallbackCosts = await ReportAggregationHelpers.ResolveDatedFallbackUnitCostsAsync(
            _db,
            saleLines.Select(l => (l.Id, l.SaleId, saleDateById[l.SaleId], l.ProductId, l.ProductVariantId, l.IsGift, l.PurchasePriceSnapshot)),
            ct);

        decimal ResolveLineCost(SaleLineRow l)
        {
            if (l.IsGift) return 0m;
            if (l.PurchasePriceSnapshot.HasValue) return l.Qty * l.PurchasePriceSnapshot.Value;
            return l.Qty * datedFallbackCosts.GetValueOrDefault(l.Id, 0m);
        }

        // 2. Sales returns / voids / exchange reversals on event date (exact match to CompleteBusinessLedger).
        var reversals = await ReportAggregationHelpers.LoadSalesReversalsAsync(
            _db, request.From, request.To, startUtc, endUtc, tz, branchIds, ct);

        // 3. Returned inventory COGS in period — valued at the ORIGINAL sale's recognized unit cost,
        //    never at the destination branch's current cost (prevents negative NetCogs on full returns).
        var returnMovements = branchIds.Count == 0
            ? new List<ReturnMovementRow>()
            : await _db.Set<InventoryMovement>().AsNoTracking()
                .Where(m => (m.MovementType == MovementType.SaleVoid
                          || m.MovementType == MovementType.SaleRefund
                          || m.MovementType == MovementType.SaleRefundDamaged)
                         && m.QtyDelta > 0
                         && m.CreatedAt >= startUtc
                         && m.CreatedAt < endUtc
                         && branchIds.Contains(m.BranchId))
                .Select(m => new ReturnMovementRow(m.BranchId, m.MovementType, m.RefId, m.ProductId, m.ProductVariantId, m.QtyDelta, m.UnitCost))
                .ToListAsync(ct);

        var returnSaleIds = returnMovements
            .Select(m => Guid.TryParse(m.RefId, out var sid) ? (Guid?)sid : null)
            .Where(sid => sid.HasValue)
            .Select(sid => sid!.Value)
            .Distinct()
            .ToList();

        var originalReturnSaleDates = returnSaleIds.Count == 0
            ? new Dictionary<Guid, DateTimeOffset>()
            : await _db.Set<Sale>().AsNoTracking()
                .Where(s => returnSaleIds.Contains(s.Id))
                .ToDictionaryAsync(s => s.Id, s => s.SaleDate, ct);

        var originalReturnSaleLines = returnSaleIds.Count == 0
            ? new List<SaleLineRow>()
            : await _db.Set<SaleItem>().AsNoTracking()
                .Where(si => returnSaleIds.Contains(si.SaleId) && !si.IsGift)
                .Select(si => new SaleLineRow(si.Id, si.SaleId, si.ProductId, si.ProductVariantId, si.Qty, si.IsGift, si.PurchasePriceSnapshot, si.DiscountAmount))
                .ToListAsync(ct);

        var originalReturnFallbackCosts = originalReturnSaleLines.Count == 0
            ? new Dictionary<Guid, decimal>()
            : await ReportAggregationHelpers.ResolveDatedFallbackUnitCostsAsync(
                _db,
                originalReturnSaleLines
                    .Where(l => originalReturnSaleDates.ContainsKey(l.SaleId))
                    .Select(l => (l.Id, l.SaleId, originalReturnSaleDates[l.SaleId], l.ProductId, l.ProductVariantId, l.IsGift, l.PurchasePriceSnapshot)),
                ct);

        decimal ResolveOriginalReturnUnitCost(ReturnMovementRow m)
        {
            if (Guid.TryParse(m.RefId, out var origSaleId))
            {
                var exactLines = originalReturnSaleLines
                    .Where(l => l.SaleId == origSaleId && l.ProductId == m.ProductId && l.ProductVariantId == m.ProductVariantId)
                    .ToList();
                if (exactLines.Count == 0)
                {
                    exactLines = originalReturnSaleLines
                        .Where(l => l.SaleId == origSaleId && l.ProductId == m.ProductId)
                        .ToList();
                }

                var totalQty = exactLines.Sum(l => l.Qty);
                if (totalQty > 0)
                {
                    var totalCost = exactLines.Sum(l => l.PurchasePriceSnapshot.HasValue
                        ? l.Qty * l.PurchasePriceSnapshot.Value
                        : l.Qty * originalReturnFallbackCosts.GetValueOrDefault(l.Id, 0m));
                    return Money.Round2(totalCost / totalQty);
                }
            }

            return m.UnitCost;
        }

        // 4. Purchase returns (`SupplierReturn`): derive cost basis for stocked items from posted
        //    SupplierReturn inventory movements (not the caller-supplied SupplierReturnItem.PurchasePrice).
        var purchaseReturns = branchIds.Count == 0
            ? new List<PurchaseReturnRow>()
            : await _db.Set<SupplierReturn>().AsNoTracking()
                .Where(sr => sr.ReturnDate >= request.From
                          && sr.ReturnDate <= request.To
                          && branchIds.Contains(sr.BranchId))
                .Select(sr => new PurchaseReturnRow(sr.Id, sr.BranchId, sr.TotalAmount))
                .ToListAsync(ct);

        var prIds = purchaseReturns.Select(pr => pr.Id).ToList();
        var prRefIds = prIds.Select(id => id.ToString()).ToList();

        var prMovementsByRefId = prRefIds.Count == 0
            ? new Dictionary<string, decimal>(StringComparer.Ordinal)
            : await _db.Set<InventoryMovement>().AsNoTracking()
                .Where(m => m.MovementType == MovementType.SupplierReturn
                         && m.RefType == "SupplierReturn"
                         && prRefIds.Contains(m.RefId))
                .GroupBy(m => m.RefId)
                .ToDictionaryAsync(
                    g => g.Key,
                    g => g.Sum(m => Math.Abs(m.QtyDelta) * m.UnitCost),
                    StringComparer.Ordinal,
                    ct);

        var prItemsByReturnId = prIds.Count == 0
            ? new Dictionary<Guid, List<PurchaseReturnItemCostRow>>()
            : (await _db.Set<SupplierReturnItem>().AsNoTracking()
                .Where(i => prIds.Contains(i.ReturnId))
                .Select(i => new PurchaseReturnItemCostRow(i.ReturnId, i.ProductId, i.Qty, i.PurchasePrice))
                .ToListAsync(ct))
                .GroupBy(i => i.ReturnId)
                .ToDictionary(g => g.Key, g => g.ToList());

        decimal ResolvePurchaseReturnCostBasis(Guid returnId)
        {
            var items = prItemsByReturnId.GetValueOrDefault(returnId) ?? new List<PurchaseReturnItemCostRow>();
            var nonStockCost = items.Where(i => !i.ProductId.HasValue).Sum(i => i.Qty * i.PurchasePrice);
            if (prMovementsByRefId.TryGetValue(returnId.ToString(), out var postedStockCost))
                return postedStockCost + nonStockCost;

            // Legacy stocked return without inventory movement rows: fall back to stored PurchasePrice.
            return items.Sum(i => i.Qty * i.PurchasePrice);
        }

        // 5. Operating expenses (`Expense`).
        var expensesQuery = _db.Set<Expense>().AsNoTracking()
            .Where(e => e.ExpenseDate >= request.From && e.ExpenseDate < endExclusiveDate);

        if (includeUnassignedBranchRows)
        {
            expensesQuery = expensesQuery.Where(e => !e.BranchId.HasValue || branchIds.Contains(e.BranchId.Value));
        }
        else
        {
            expensesQuery = expensesQuery.Where(e => e.BranchId.HasValue && branchIds.Contains(e.BranchId.Value));
        }

        var expenses = await expensesQuery
            .Select(e => new { e.BranchId, e.Category, e.Amount })
            .ToListAsync(ct);

        var unassignedExpenses = expenses.Where(e => !e.BranchId.HasValue).Sum(e => e.Amount);
        var expensesByCategory = expenses
            .GroupBy(e => e.Category, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Sum(e => e.Amount))
            .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new ExpenseCategoryLineDto(g.Key, g.Sum(e => e.Amount)))
            .ToList();

        // 6. Explicitly excluded non-P&L cash/liability movements (informational only; zero effect on NetProfit).
        var excludedSavings = branchIds.Count == 0
            ? 0m
            : await _db.Set<CustomerSavingsLedgerEntry>().AsNoTracking()
                .Where(e => e.EntryType == SavingsLedgerEntryType.Deposit
                         && e.EntryDate >= request.From
                         && e.EntryDate < endExclusiveDate
                         && e.BranchId.HasValue
                         && branchIds.Contains(e.BranchId.Value))
                .SumAsync(e => (decimal?)e.Credit, ct) ?? 0m;

        decimal excludedAdvancesDisbursed = 0m;
        decimal excludedAdvancesRepaid = 0m;
        if (isLiveOwner)
        {
            var advQuery = _db.Set<EmployeeAdvanceLedgerEntry>().AsNoTracking()
                .Where(e => e.EntryDate >= request.From && e.EntryDate < endExclusiveDate);
            if (includeUnassignedBranchRows)
            {
                advQuery = advQuery.Where(e => !e.BranchId.HasValue || branchIds.Contains(e.BranchId.Value));
            }
            else
            {
                advQuery = advQuery.Where(e => e.BranchId.HasValue && branchIds.Contains(e.BranchId.Value));
            }

            var advEntries = await advQuery
                .Select(e => new { e.EntryType, e.Debit, e.Credit })
                .ToListAsync(ct);

            excludedAdvancesDisbursed = advEntries
                .Where(e => e.EntryType == EmployeeAdvanceLedgerEntryType.Disbursement
                         || e.EntryType == EmployeeAdvanceLedgerEntryType.DisbursementReversal)
                .Sum(e => e.Debit - e.Credit);
            excludedAdvancesRepaid = advEntries
                .Where(e => e.EntryType == EmployeeAdvanceLedgerEntryType.Repayment
                         || e.EntryType == EmployeeAdvanceLedgerEntryType.SalaryDeduction
                         || e.EntryType == EmployeeAdvanceLedgerEntryType.RepaymentReversal)
                .Sum(e => e.Credit - e.Debit);
        }

        var transfersQuery = _db.Set<InternalTransfer>().AsNoTracking()
            .Where(t => t.TransferDate >= request.From && t.TransferDate < endExclusiveDate);
        if (includeUnassignedBranchRows)
        {
            transfersQuery = transfersQuery.Where(t =>
                (!t.FromBranchId.HasValue && !t.ToBranchId.HasValue)
                || (t.FromBranchId.HasValue && branchIds.Contains(t.FromBranchId.Value))
                || (t.ToBranchId.HasValue && branchIds.Contains(t.ToBranchId.Value)));
        }
        else
        {
            transfersQuery = transfersQuery.Where(t =>
                (t.FromBranchId.HasValue && branchIds.Contains(t.FromBranchId.Value))
                || (t.ToBranchId.HasValue && branchIds.Contains(t.ToBranchId.Value)));
        }
        var excludedTransfers = await transfersQuery.SumAsync(t => (decimal?)t.Amount, ct) ?? 0m;

        var invoicePaymentsReceived = branchIds.Count == 0
            ? 0m
            : await (from cp in _db.Set<CustomerPayment>().AsNoTracking()
                     join s in _db.Set<Sale>().AsNoTracking() on cp.SaleId equals s.Id
                     where cp.PaymentDate >= request.From
                        && cp.PaymentDate < endExclusiveDate
                        && InvoiceType.CompletedSaleTypes.Contains(s.InvoiceType)
                        && branchIds.Contains(s.BranchId)
                     select (decimal?)cp.Amount).SumAsync(ct) ?? 0m;

        var accountPaymentsReceived = branchIds.Count == 0
            ? 0m
            : await _db.Set<CustomerAccountPayment>().AsNoTracking()
                .Where(ap => ap.PaymentDate >= request.From
                          && ap.PaymentDate < endExclusiveDate
                          && branchIds.Contains(ap.BranchId))
                .SumAsync(ap => (decimal?)ap.Amount, ct) ?? 0m;

        decimal excludedUdhaariUnitemized = 0m;
        decimal excludedUdhaariCashGiven = 0m;
        if (branchIds.Count > 0)
        {
            var udhaariRows = await _db.Set<CustomerUdhaari>().AsNoTracking()
                .Where(u => u.EntryDate >= request.From
                         && u.EntryDate < endExclusiveDate
                         && branchIds.Contains(u.BranchId))
                .Select(u => new { u.UdhaariType, u.Amount })
                .ToListAsync(ct);

            var udhaariRevRows = await (
                from r in _db.Set<CustomerUdhaariReversal>().AsNoTracking()
                join u in _db.Set<CustomerUdhaari>().AsNoTracking() on r.CustomerUdhaariId equals u.Id
                where r.ReversalDate >= request.From
                   && r.ReversalDate < endExclusiveDate
                   && branchIds.Contains(r.BranchId)
                select new { u.UdhaariType, r.Amount })
                .ToListAsync(ct);

            excludedUdhaariUnitemized = Money.Round2(
                udhaariRows.Where(u => u.UdhaariType == CustomerUdhaariType.UnitemizedCredit).Sum(u => u.Amount)
                - udhaariRevRows.Where(r => r.UdhaariType == CustomerUdhaariType.UnitemizedCredit).Sum(r => r.Amount));
            excludedUdhaariCashGiven = Money.Round2(
                udhaariRows.Where(u => u.UdhaariType == CustomerUdhaariType.CashGiven).Sum(u => u.Amount)
                - udhaariRevRows.Where(r => r.UdhaariType == CustomerUdhaariType.CashGiven).Sum(r => r.Amount));
        }

        // 7. Compute per-branch and consolidated P&L metrics.
        var saleLinesBySaleId = saleLines.GroupBy(l => l.SaleId).ToDictionary(g => g.Key, g => g.ToList());
        var salesByBranch = sales.GroupBy(s => s.BranchId).ToDictionary(g => g.Key, g => g.ToList());
        var reversalsByBranch = reversals.GroupBy(r => r.BranchId).ToDictionary(g => g.Key, g => g.Sum(r => r.Amount));
        var movementsByBranch = returnMovements.GroupBy(m => m.BranchId).ToDictionary(g => g.Key, g => g.ToList());
        var prByBranch = purchaseReturns.GroupBy(pr => pr.BranchId).ToDictionary(g => g.Key, g => g.ToList());
        var expensesByBranch = expenses
            .Where(e => e.BranchId.HasValue)
            .GroupBy(e => e.BranchId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(e => e.Amount));

        var byBranch = new List<BranchProfitAndLossDto>(branches.Count);
        foreach (var branch in branches)
        {
            var bSales = salesByBranch.GetValueOrDefault(branch.Id) ?? new List<SaleHeaderRow>();
            decimal bRevenue = bSales.Sum(s => s.GrandTotal);
            decimal bSavingsDisc = bSales.Sum(s => Math.Max(0m, s.SavingsBenefitDiscountAmount));
            decimal bRegularBillDisc = bSales.Sum(s => Math.Max(0m, s.Discount - Math.Max(0m, s.SavingsBenefitDiscountAmount)));
            decimal bLineDisc = 0m;
            decimal bGrossCogs = 0m;

            foreach (var s in bSales)
            {
                if (!saleLinesBySaleId.TryGetValue(s.Id, out var lines)) continue;
                bLineDisc += lines.Sum(l => l.DiscountAmount);
                bGrossCogs += lines.Sum(ResolveLineCost);
            }

            var bMovements = movementsByBranch.GetValueOrDefault(branch.Id) ?? new List<ReturnMovementRow>();
            var bReturnedSellableCogs = bMovements
                .Where(m => m.MovementType == MovementType.SaleVoid || m.MovementType == MovementType.SaleRefund)
                .Sum(m => m.QtyDelta * ResolveOriginalReturnUnitCost(m));
            var bReturnedDamagedValue = bMovements
                .Where(m => m.MovementType == MovementType.SaleRefundDamaged)
                .Sum(m => m.QtyDelta * ResolveOriginalReturnUnitCost(m));

            var bPrs = prByBranch.GetValueOrDefault(branch.Id) ?? new List<PurchaseReturnRow>();
            var bPrTotal = bPrs.Sum(pr => pr.TotalAmount);
            var bPrCost = bPrs.Sum(pr => ResolvePurchaseReturnCostBasis(pr.Id));

            var metrics = ProfitAndLossCalculator.Compute(
                grossSalesRevenueAfterDiscounts: bRevenue,
                lineDiscounts: bLineDisc,
                regularBillDiscounts: bRegularBillDisc,
                savingsBenefitDiscounts: bSavingsDisc,
                salesReturns: reversalsByBranch.GetValueOrDefault(branch.Id),
                grossCogs: bGrossCogs,
                returnedSellableCogs: bReturnedSellableCogs,
                returnedDamagedValue: bReturnedDamagedValue,
                purchaseReturnsTotal: bPrTotal,
                purchaseReturnsCostBasis: bPrCost,
                operatingExpenses: expensesByBranch.GetValueOrDefault(branch.Id));

            byBranch.Add(new BranchProfitAndLossDto(branch.Id, branch.Name, metrics));
        }

        var summary = ProfitAndLossCalculator.Compute(
            grossSalesRevenueAfterDiscounts: byBranch.Sum(b => b.Metrics.GrossSalesRevenue),
            lineDiscounts: byBranch.Sum(b => b.Metrics.LineDiscounts),
            regularBillDiscounts: byBranch.Sum(b => b.Metrics.RegularBillDiscounts),
            savingsBenefitDiscounts: byBranch.Sum(b => b.Metrics.SavingsBenefitDiscounts),
            salesReturns: byBranch.Sum(b => b.Metrics.SalesReturns),
            grossCogs: byBranch.Sum(b => b.Metrics.GrossCogs),
            returnedSellableCogs: byBranch.Sum(b => b.Metrics.ReturnedSellableCogs),
            returnedDamagedValue: byBranch.Sum(b => b.Metrics.ReturnedDamagedValue),
            purchaseReturnsTotal: byBranch.Sum(b => b.Metrics.PurchaseReturnsTotal),
            purchaseReturnsCostBasis: byBranch.Sum(b => b.Metrics.PurchaseReturnsCostBasis),
            operatingExpenses: byBranch.Sum(b => b.Metrics.OperatingExpenses) + unassignedExpenses);

        return new ProfitAndLossReportDto(
            From: request.From,
            To: request.To,
            Summary: summary,
            UnassignedOperatingExpenses: unassignedExpenses,
            ExpensesByCategory: expensesByCategory,
            ByBranch: byBranch,
            ExcludedNonPnlItems: new ExcludedNonPnlItemsDto(
                SavingsDeposits: excludedSavings,
                EmployeeAdvancesDisbursed: excludedAdvancesDisbursed,
                EmployeeAdvancesRepaid: excludedAdvancesRepaid,
                InternalTransfers: excludedTransfers,
                CustomerPaymentsReceived: invoicePaymentsReceived + accountPaymentsReceived,
                ManualUdhaariUnitemized: excludedUdhaariUnitemized,
                ManualUdhaariCashGiven: excludedUdhaariCashGiven));
    }

    private sealed record SaleHeaderRow(Guid Id, Guid BranchId, DateTimeOffset SaleDate, decimal GrandTotal, decimal Discount, decimal SavingsBenefitDiscountAmount);
    private sealed record SaleLineRow(Guid Id, Guid SaleId, Guid? ProductId, Guid? ProductVariantId, decimal Qty, bool IsGift, decimal? PurchasePriceSnapshot, decimal DiscountAmount);
    private sealed record ReturnMovementRow(Guid BranchId, string MovementType, string RefId, Guid ProductId, Guid? ProductVariantId, decimal QtyDelta, decimal UnitCost);
    private sealed record PurchaseReturnRow(Guid Id, Guid BranchId, decimal TotalAmount);
    private sealed record PurchaseReturnItemCostRow(Guid ReturnId, Guid? ProductId, decimal Qty, decimal PurchasePrice);
}
