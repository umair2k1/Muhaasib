using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.FinanceOps;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Platform;
using Muhaasib.Domain.Purchasing;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Savings;
using Muhaasib.Domain.Suppliers;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Domain.Wasooli;

namespace Muhaasib.Application.Cash;

/// <summary>
/// Single source of truth for per-shop daily cash calculation (§12.3) and day-end closing reconciliation (§14.3).
/// Ensures zero double counting and preserves historical closed-day accuracy:
/// - same-day sale cash vs prior-sale cash payments vs direct account cash payments,
/// - wasooli worker-held cash collections vs verified shop cash deposits (attributed to verification day),
/// - registered-supplier upfront purchase payments vs unregistered walk-in cash purchases,
/// - attributed cash liability repayments deducted from this branch's ShopCash drawer,
/// - voids/refunds/credit-given scoped accurately to the requested business date.
/// </summary>
public static class DayEndCashCalculator
{
    public static async Task<CashMovementSummaryDto> ComputeCashSummaryAsync(
        IReportingDbContext db,
        Guid tenantId,
        Guid branchId,
        DateOnly date,
        decimal openingCash,
        CancellationToken ct)
    {
        var tenantTimezone = await db.Set<Tenant>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => t.Id == tenantId)
            .Select(t => t.Timezone)
            .FirstOrDefaultAsync(ct) ?? "Asia/Kolkata";

        var (startUtc, endUtc) = CashHelper.ResolveBusinessDayUtcBounds(date, tenantTimezone);

        // Identify sales that were voided on or before the end of this business day.
        // Voids executed on a later open day must NOT retroactively alter an earlier closed day's expected cash.
        var voidedOnOrBeforeDayIds = await LoadSaleIdsVoidedOnOrBeforeAsync(db, tenantId, branchId, endUtc, ct);

        // 1. Direct sale payments (split between today's sales vs prior-day sales)
        var salePayments = await (
            from cp in db.Set<CustomerPayment>().IgnoreQueryFilters().AsNoTracking()
            join s in db.Set<Sale>().IgnoreQueryFilters().AsNoTracking() on cp.SaleId equals s.Id
            where cp.TenantId == tenantId
                && s.TenantId == tenantId
                && s.BranchId == branchId
                && cp.PaymentDate == date
                && cp.PaymentMode == PaymentMode.Cash
            select new { cp.SaleId, s.Status, cp.Amount, s.SaleDate })
            .ToListAsync(ct);

        var activeSalePayments = salePayments
            .Where(p => p.Status != SaleStatus.Voided
                || !voidedOnOrBeforeDayIds.Contains(p.SaleId))
            .ToList();

        // For legacy voided rows with no audit log timestamp, fall back to excluding them only if sale happened on this day.
        var auditedVoidedIds = await LoadAllAuditedVoidedSaleIdsAsync(db, tenantId, branchId, ct);
        activeSalePayments = activeSalePayments
            .Where(p => p.Status != SaleStatus.Voided
                || auditedVoidedIds.Contains(p.SaleId)
                || !(p.SaleDate >= startUtc && p.SaleDate < endUtc))
            .ToList();

        decimal cashSalesCollected = activeSalePayments
            .Where(p => p.SaleDate >= startUtc && p.SaleDate < endUtc)
            .Sum(p => p.Amount);
        decimal priorSaleCashPaymentsCollected = activeSalePayments
            .Where(p => p.SaleDate < startUtc || p.SaleDate >= endUtc)
            .Sum(p => p.Amount);

        // 2. Direct shop customer account payments (EXCLUDE wasooli worker collections — those enter shop cash only on verified deposit!)
        var wasooliPaymentIds = db.Set<WasooliCollection>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(wc => wc.TenantId == tenantId)
            .Select(wc => wc.CustomerAccountPaymentId);

        decimal directAccountCashPaymentsCollected = await db.Set<CustomerAccountPayment>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(ap => ap.TenantId == tenantId
                && ap.BranchId == branchId
                && ap.PaymentDate == date
                && ap.PaymentMode == PaymentMode.Cash
                && !wasooliPaymentIds.Contains(ap.Id))
            .SumAsync(ap => (decimal?)ap.Amount, ct) ?? 0m;

        decimal customerCashPaymentsTotal = Money.Round2(priorSaleCashPaymentsCollected + directAccountCashPaymentsCollected);

        // 3. Verified wasooli worker cash deposits handed into this shop drawer on this date
        decimal verifiedWasooliDepositsIn = await db.Set<WorkerCashLedgerEntry>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.TenantId == tenantId
                && e.BranchId == branchId
                && e.EntryDate == date
                && e.Credit > 0m)
            .SumAsync(e => (decimal?)e.Credit, ct) ?? 0m;

        // 4. Customer savings cash deposits / withdrawals (liabilities, never revenue)
        decimal savingsCashDepositsIn = await db.Set<CustomerSavingsLedgerEntry>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.TenantId == tenantId
                && e.BranchId == branchId
                && e.EntryDate == date
                && e.EntryType == SavingsLedgerEntryType.Deposit
                && e.PaymentMode == SavingsPaymentMode.Cash)
            .SumAsync(e => (decimal?)e.Credit, ct) ?? 0m;

        decimal savingsCashWithdrawalsOut = await db.Set<CustomerSavingsLedgerEntry>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.TenantId == tenantId
                && e.BranchId == branchId
                && e.EntryDate == date
                && e.EntryType == SavingsLedgerEntryType.Withdrawal
                && e.PaymentMode == SavingsPaymentMode.Cash)
            .SumAsync(e => (decimal?)e.Debit, ct) ?? 0m;

        // 5. Cash expenses
        decimal cashExpensesOut = await db.Set<Expense>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.TenantId == tenantId
                && e.BranchId == branchId
                && e.ExpenseDate == date
                && e.PaymentMode == ExpensePaymentMode.Cash)
            .SumAsync(e => (decimal?)e.Amount, ct) ?? 0m;

        // 6. Cash supplier payments (includes upfront payments for registered-supplier purchases)
        decimal cashSupplierPaymentsOut = await db.Set<SupplierTransaction>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => t.TenantId == tenantId
                && t.BranchId == branchId
                && t.TxnDate == date
                && t.Type == SupplierTransactionType.Payment
                && t.PaymentMode == SupplierPaymentMode.Cash)
            .SumAsync(t => (decimal?)t.Amount, ct) ?? 0m;

        // 7. Upfront cash purchases from unregistered sellers (SupplierId == null, no SupplierTransaction row created)
        decimal unregisteredCashPurchasesOut = await db.Set<Muhaasib.Domain.Purchasing.PurchaseInvoice>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(p => p.TenantId == tenantId
                && p.BranchId == branchId
                && p.PurchaseDate == date
                && p.SupplierId == null
                && p.AmountPaid > 0m
                && p.PaymentMode == SupplierPaymentMode.Cash)
            .SumAsync(p => (decimal?)p.AmountPaid, ct) ?? 0m;

        // 8. Cash employee advance disbursements & repayments (net reversals included)
        var advanceCashEntries = await db.Set<EmployeeAdvanceLedgerEntry>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.TenantId == tenantId
                && e.BranchId == branchId
                && e.EntryDate == date
                && e.PaymentMode == ExpensePaymentMode.Cash)
            .Select(e => new { e.EntryType, e.Debit, e.Credit })
            .ToListAsync(ct);

        decimal cashEmployeeAdvancesDisbursedOut = advanceCashEntries
            .Where(e => e.EntryType == EmployeeAdvanceLedgerEntryType.Disbursement)
            .Sum(e => e.Debit)
            - advanceCashEntries
                .Where(e => e.EntryType == EmployeeAdvanceLedgerEntryType.DisbursementReversal)
                .Sum(e => e.Credit);

        decimal cashEmployeeAdvanceRepaymentsIn = advanceCashEntries
            .Where(e => e.EntryType == EmployeeAdvanceLedgerEntryType.Repayment)
            .Sum(e => e.Credit)
            - advanceCashEntries
                .Where(e => e.EntryType == EmployeeAdvanceLedgerEntryType.RepaymentReversal)
                .Sum(e => e.Debit);

        // 9. This branch's ShopCash account IDs (used for internal transfers & attributed liability repayments)
        var shopCashAccountIds = await db.Set<FinancialAccount>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(a => a.TenantId == tenantId
                && a.AccountType == FinancialAccountType.ShopCash
                && a.BranchId == branchId)
            .Select(a => a.Id)
            .ToListAsync(ct);

        decimal cashLiabilityRepaymentsOut = 0m;
        decimal cashUdhaariGivenOut = 0m;
        decimal cashUdhaariReversalsIn = 0m;
        decimal internalTransfersIn = 0m;
        decimal internalTransfersOut = 0m;

        if (shopCashAccountIds.Count > 0)
        {
            cashLiabilityRepaymentsOut = await db.Set<LiabilityPayment>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(lp => lp.TenantId == tenantId
                    && lp.PaymentDate == date
                    && lp.PaymentMode == PaymentMode.Cash
                    && lp.PaymentAccountId.HasValue
                    && shopCashAccountIds.Contains(lp.PaymentAccountId.Value))
                .SumAsync(lp => (decimal?)lp.Amount, ct) ?? 0m;

            cashUdhaariGivenOut = await db.Set<CustomerUdhaari>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(u => u.TenantId == tenantId
                    && u.BranchId == branchId
                    && u.EntryDate == date
                    && u.UdhaariType == CustomerUdhaariType.CashGiven
                    && u.PaymentMode == PaymentMode.Cash
                    && u.PaymentAccountId.HasValue
                    && shopCashAccountIds.Contains(u.PaymentAccountId.Value))
                .SumAsync(u => (decimal?)u.Amount, ct) ?? 0m;

            cashUdhaariReversalsIn = await db.Set<CustomerUdhaariReversal>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(r => r.TenantId == tenantId
                    && r.BranchId == branchId
                    && r.ReversalDate == date
                    && r.PaymentAccountId.HasValue
                    && shopCashAccountIds.Contains(r.PaymentAccountId.Value))
                .SumAsync(r => (decimal?)r.Amount, ct) ?? 0m;

            internalTransfersIn = await db.Set<InternalTransfer>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(t => t.TenantId == tenantId
                    && t.TransferDate == date
                    && shopCashAccountIds.Contains(t.ToAccountId))
                .SumAsync(t => (decimal?)t.Amount, ct) ?? 0m;

            internalTransfersOut = await db.Set<InternalTransfer>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(t => t.TenantId == tenantId
                    && t.TransferDate == date
                    && shopCashAccountIds.Contains(t.FromAccountId))
                .SumAsync(t => (decimal?)t.Amount, ct) ?? 0m;
        }

        var expectedClosingCash = Money.Round2(
            openingCash
            + cashSalesCollected
            + customerCashPaymentsTotal
            + verifiedWasooliDepositsIn
            + savingsCashDepositsIn
            + cashEmployeeAdvanceRepaymentsIn
            + cashUdhaariReversalsIn
            + internalTransfersIn
            - savingsCashWithdrawalsOut
            - cashExpensesOut
            - cashSupplierPaymentsOut
            - unregisteredCashPurchasesOut
            - cashEmployeeAdvancesDisbursedOut
            - cashUdhaariGivenOut
            - cashLiabilityRepaymentsOut
            - internalTransfersOut);

        return new CashMovementSummaryDto(
            OpeningCash: Money.Round2(openingCash),
            CashSalesCollected: Money.Round2(cashSalesCollected),
            PriorSaleCashPaymentsCollected: Money.Round2(priorSaleCashPaymentsCollected),
            DirectAccountCashPaymentsCollected: Money.Round2(directAccountCashPaymentsCollected),
            CustomerCashPaymentsTotal: customerCashPaymentsTotal,
            VerifiedWasooliDepositsIn: Money.Round2(verifiedWasooliDepositsIn),
            SavingsCashDepositsIn: Money.Round2(savingsCashDepositsIn),
            SavingsCashWithdrawalsOut: Money.Round2(savingsCashWithdrawalsOut),
            CashExpensesOut: Money.Round2(cashExpensesOut),
            CashSupplierPaymentsOut: Money.Round2(cashSupplierPaymentsOut),
            UnregisteredCashPurchasesOut: Money.Round2(unregisteredCashPurchasesOut),
            CashEmployeeAdvancesDisbursedOut: Money.Round2(cashEmployeeAdvancesDisbursedOut),
            CashEmployeeAdvanceRepaymentsIn: Money.Round2(cashEmployeeAdvanceRepaymentsIn),
            InternalTransfersIn: Money.Round2(internalTransfersIn),
            InternalTransfersOut: Money.Round2(internalTransfersOut),
            ExpectedClosingCash: expectedClosingCash,
            CashLiabilityRepaymentsOut: Money.Round2(cashLiabilityRepaymentsOut),
            CashUdhaariGivenOut: Money.Round2(cashUdhaariGivenOut),
            CashUdhaariReversalsIn: Money.Round2(cashUdhaariReversalsIn));
    }

    public static async Task<DayEndClosingReportDto> BuildFullReportAsync(
        IReportingDbContext db,
        Guid tenantId,
        Branch branch,
        DateOnly date,
        CancellationToken ct,
        bool canManageWasooli = true,
        Guid? restrictedWorkerUserId = null,
        bool canViewLiabilities = true)
    {
        var tenantTimezone = await db.Set<Tenant>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => t.Id == tenantId)
            .Select(t => t.Timezone)
            .FirstOrDefaultAsync(ct) ?? "Asia/Kolkata";

        var (startUtc, endUtc) = CashHelper.ResolveBusinessDayUtcBounds(date, tenantTimezone);

        var session = await db.Set<DailyCashSession>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.TenantId == tenantId
                && s.BranchId == branch.Id
                && s.BusinessDate == date, ct);

        var openingCash = session?.OpeningCash ?? 0m;
        var cashCalc = await ComputeCashSummaryAsync(db, tenantId, branch.Id, date, openingCash, ct);

        // Sales on date (TaxInvoices only); void status evaluated as of endUtc so later voids don't corrupt closed days.
        var voidedOnOrBeforeDayIds = await LoadSaleIdsVoidedOnOrBeforeAsync(db, tenantId, branch.Id, endUtc, ct);
        var auditedVoidedIds = await LoadAllAuditedVoidedSaleIdsAsync(db, tenantId, branch.Id, ct);

        var salesOnDate = await db.Set<Sale>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(s => s.TenantId == tenantId
                && s.BranchId == branch.Id
                && InvoiceType.CompletedSaleTypes.Contains(s.InvoiceType)
                && s.SaleDate >= startUtc
                && s.SaleDate < endUtc)
            .Select(s => new { s.Id, s.Status, s.GrandTotal, s.ExchangeCreditApplied })
            .ToListAsync(ct);

        bool WasVoidedByEndOfDay(Guid saleId, string status)
            => status == SaleStatus.Voided && (voidedOnOrBeforeDayIds.Contains(saleId) || !auditedVoidedIds.Contains(saleId));

        var voidedSales = salesOnDate.Where(s => WasVoidedByEndOfDay(s.Id, s.Status)).ToList();
        var nonVoidedSales = salesOnDate.Where(s => !WasVoidedByEndOfDay(s.Id, s.Status)).ToList();

        decimal grossSalesRevenue = Money.Round2(nonVoidedSales.Sum(s => s.GrandTotal));
        decimal voidedSalesAmount = Money.Round2(voidedSales.Sum(s => s.GrandTotal));

        // Returns refunded on this exact business date (from append-only audit records — covers BOTH partial & full refunds!).
        var refundAuditJsons = await db.Set<AuditLogEntry>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(a => a.TenantId == tenantId
                && a.BranchId == branch.Id
                && a.Action == "sale.refunded"
                && a.EntityType == "Sale"
                && a.OccurredAt >= startUtc
                && a.OccurredAt < endUtc)
            .Select(a => a.ChangesJson)
            .ToListAsync(ct);

        decimal returnsRefundedAmount = Money.Round2(refundAuditJsons.Sum(ParseRefundAmount));

        // Credit given AS OF requested date (never using mutable current Sale.AmountPaid which includes later payments!).
        decimal creditGiven = 0m;
        var nonVoidedIds = nonVoidedSales.Select(s => s.Id).ToList();
        if (nonVoidedIds.Count > 0)
        {
            var paidOnOrBeforeDate = await db.Set<CustomerPayment>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(cp => cp.TenantId == tenantId
                    && nonVoidedIds.Contains(cp.SaleId)
                    && cp.PaymentDate <= date)
                .GroupBy(cp => cp.SaleId)
                .Select(g => new { SaleId = g.Key, Paid = g.Sum(x => x.Amount) })
                .ToDictionaryAsync(x => x.SaleId, x => x.Paid, ct);

            var allocsOnOrBefore = await db.Set<CustomerPaymentAllocation>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(a => a.TenantId == tenantId
                    && a.SaleId != null
                    && nonVoidedIds.Contains(a.SaleId.Value)
                    && a.CreatedAt < endUtc)
                .Select(a => new { a.Id, SaleId = a.SaleId!.Value, a.Amount })
                .ToListAsync(ct);

            var reversedAllocIdsByEndOfDay = allocsOnOrBefore.Count == 0
                ? new HashSet<Guid>()
                : (await db.Set<CustomerPaymentAllocationReversal>()
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(r => r.TenantId == tenantId
                        && r.SaleId != null
                        && nonVoidedIds.Contains(r.SaleId.Value)
                        && r.CreatedAt < endUtc)
                    .Select(r => r.CustomerPaymentAllocationId)
                    .ToListAsync(ct)).ToHashSet();

            var allocatedBySale = allocsOnOrBefore
                .Where(a => !reversedAllocIdsByEndOfDay.Contains(a.Id))
                .GroupBy(a => a.SaleId)
                .ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));

            creditGiven = Money.Round2(nonVoidedSales.Sum(s =>
            {
                var paid = paidOnOrBeforeDate.TryGetValue(s.Id, out var p) ? p : 0m;
                var alloc = allocatedBySale.TryGetValue(s.Id, out var a) ? a : 0m;
                return Math.Max(0m, s.GrandTotal - paid - alloc - s.ExchangeCreditApplied);
            }));
        }

        // Collections by method (CustomerPayment + CustomerAccountPayment, excluding duplicate allocations)
        var allSalePayments = await (
            from cp in db.Set<CustomerPayment>().IgnoreQueryFilters().AsNoTracking()
            join s in db.Set<Sale>().IgnoreQueryFilters().AsNoTracking() on cp.SaleId equals s.Id
            where cp.TenantId == tenantId
                && s.TenantId == tenantId
                && s.BranchId == branch.Id
                && cp.PaymentDate == date
            select new { cp.SaleId, s.Status, s.SaleDate, cp.PaymentMode, cp.Amount })
            .ToListAsync(ct);

        var effectiveSalePayments = allSalePayments
            .Where(p => p.Status != SaleStatus.Voided
                || (!voidedOnOrBeforeDayIds.Contains(p.SaleId)
                    && (auditedVoidedIds.Contains(p.SaleId) || !(p.SaleDate >= startUtc && p.SaleDate < endUtc))))
            .ToList();

        var allAccountPayments = await db.Set<CustomerAccountPayment>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(ap => ap.TenantId == tenantId
                && ap.BranchId == branch.Id
                && ap.PaymentDate == date)
            .Select(ap => new { ap.PaymentMode, ap.Amount })
            .ToListAsync(ct);

        decimal cCash = 0m, cUpi = 0m, cDebit = 0m, cCredit = 0m, cSavings = 0m, cOther = 0m;
        void AddMethod(string mode, decimal amount)
        {
            var m = mode.Trim();
            if (string.Equals(m, PaymentMode.Cash, StringComparison.OrdinalIgnoreCase)) cCash += amount;
            else if (string.Equals(m, PaymentMode.UPI, StringComparison.OrdinalIgnoreCase)) cUpi += amount;
            else if (string.Equals(m, PaymentMode.DebitCard, StringComparison.OrdinalIgnoreCase)) cDebit += amount;
            else if (string.Equals(m, PaymentMode.CreditCard, StringComparison.OrdinalIgnoreCase)) cCredit += amount;
            else if (string.Equals(m, PaymentMode.SavingsRedemption, StringComparison.OrdinalIgnoreCase)) cSavings += amount;
            else cOther += amount;
        }

        foreach (var p in effectiveSalePayments) AddMethod(p.PaymentMode, p.Amount);
        foreach (var ap in allAccountPayments) AddMethod(ap.PaymentMode, ap.Amount);

        var collectionsByMethod = new CollectionMethodTotalsDto(
            Money.Round2(cCash),
            Money.Round2(cUpi),
            Money.Round2(cDebit),
            Money.Round2(cCredit),
            Money.Round2(cSavings),
            Money.Round2(cOther),
            Money.Round2(cCash + cUpi + cDebit + cCredit + cSavings + cOther));

        // Savings deposits & withdrawals (liabilities, never revenue)
        var savingsEntries = await db.Set<CustomerSavingsLedgerEntry>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.TenantId == tenantId
                && e.BranchId == branch.Id
                && e.EntryDate == date
                && (e.EntryType == SavingsLedgerEntryType.Deposit || e.EntryType == SavingsLedgerEntryType.Withdrawal))
            .Select(e => new { e.EntryType, e.Credit, e.Debit })
            .ToListAsync(ct);

        decimal savingsDeposits = Money.Round2(savingsEntries.Where(e => e.EntryType == SavingsLedgerEntryType.Deposit).Sum(e => e.Credit));
        decimal savingsWithdrawals = Money.Round2(savingsEntries.Where(e => e.EntryType == SavingsLedgerEntryType.Withdrawal).Sum(e => e.Debit));

        // Expenses (all modes)
        var expenses = await db.Set<Expense>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.TenantId == tenantId && e.BranchId == branch.Id && e.ExpenseDate == date)
            .Select(e => new { e.Amount, e.PaymentMode })
            .ToListAsync(ct);

        decimal expensesTotal = Money.Round2(expenses.Sum(e => e.Amount));
        decimal expensesCash = Money.Round2(expenses.Where(e => e.PaymentMode == ExpensePaymentMode.Cash).Sum(e => e.Amount));

        // Supplier payments (all modes)
        var supplierPayments = await db.Set<SupplierTransaction>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => t.TenantId == tenantId
                && t.BranchId == branch.Id
                && t.TxnDate == date
                && t.Type == SupplierTransactionType.Payment)
            .Select(t => new { t.Amount, t.PaymentMode })
            .ToListAsync(ct);

        decimal supplierPaymentsTotal = Money.Round2(supplierPayments.Sum(t => t.Amount));
        decimal supplierPaymentsCash = Money.Round2(supplierPayments.Where(t => t.PaymentMode == SupplierPaymentMode.Cash).Sum(t => t.Amount));

        // Unregistered seller upfront purchases
        var unregPurchases = await db.Set<Muhaasib.Domain.Purchasing.PurchaseInvoice>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(p => p.TenantId == tenantId
                && p.BranchId == branch.Id
                && p.PurchaseDate == date
                && p.SupplierId == null
                && p.AmountPaid > 0m)
            .Select(p => new { p.AmountPaid, p.PaymentMode })
            .ToListAsync(ct);

        decimal unregTotal = Money.Round2(unregPurchases.Sum(p => p.AmountPaid));
        decimal unregCash = Money.Round2(unregPurchases.Where(p => p.PaymentMode == SupplierPaymentMode.Cash).Sum(p => p.AmountPaid));

        // Wasooli worker cash summary (authorized: managers see all; collectors see self; others see empty).
        var workerSummaries = new List<WorkerCashDaySummaryDto>();
        if (canManageWasooli || restrictedWorkerUserId.HasValue)
        {
            var colQuery = db.Set<WasooliCollection>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(wc => wc.TenantId == tenantId
                    && wc.BranchId == branch.Id
                    && wc.CollectionDate == date
                    && wc.PaymentMode == PaymentMode.Cash);
            if (!canManageWasooli && restrictedWorkerUserId.HasValue)
                colQuery = colQuery.Where(wc => wc.WorkerUserId == restrictedWorkerUserId.Value);

            var dayCollections = await colQuery
                .GroupBy(wc => wc.WorkerUserId)
                .Select(g => new { WorkerUserId = g.Key, Total = g.Sum(x => x.Amount) })
                .ToListAsync(ct);

            // Pending deposits attributed to DepositDate; Verified deposits attributed to verification day (VerifiedAt in tenant TZ == date)!
            var pendingDepQuery = db.Set<WasooliDeposit>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(wd => wd.TenantId == tenantId
                    && wd.BranchId == branch.Id
                    && wd.Status == WasooliDepositStatus.PendingVerification
                    && wd.DepositDate == date);
            var verifiedDepQuery = db.Set<WasooliDeposit>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(wd => wd.TenantId == tenantId
                    && wd.BranchId == branch.Id
                    && wd.Status == WasooliDepositStatus.Verified
                    && wd.VerifiedAt.HasValue
                    && wd.VerifiedAt.Value >= startUtc
                    && wd.VerifiedAt.Value < endUtc);

            if (!canManageWasooli && restrictedWorkerUserId.HasValue)
            {
                pendingDepQuery = pendingDepQuery.Where(wd => wd.WorkerUserId == restrictedWorkerUserId.Value);
                verifiedDepQuery = verifiedDepQuery.Where(wd => wd.WorkerUserId == restrictedWorkerUserId.Value);
            }

            var pendingDeps = await pendingDepQuery
                .Select(wd => new { wd.WorkerUserId, wd.DeclaredDepositAmount })
                .ToListAsync(ct);
            var verifiedDeps = await verifiedDepQuery
                .Select(wd => new { wd.WorkerUserId, VerifiedAmount = wd.VerifiedAmount ?? 0m })
                .ToListAsync(ct);

            var workerIds = dayCollections.Select(x => x.WorkerUserId)
                .Union(pendingDeps.Select(x => x.WorkerUserId))
                .Union(verifiedDeps.Select(x => x.WorkerUserId))
                .Distinct()
                .ToList();

            var workerCashInHandMap = workerIds.Count == 0
                ? new Dictionary<Guid, decimal>()
                : await db.Set<WorkerCashLedgerEntry>()
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(e => e.TenantId == tenantId && workerIds.Contains(e.WorkerUserId))
                    .GroupBy(e => e.WorkerUserId)
                    .Select(g => new { WorkerUserId = g.Key, Balance = g.Sum(x => x.Debit - x.Credit) })
                    .ToDictionaryAsync(x => x.WorkerUserId, x => x.Balance, ct);

            var workerNames = workerIds.Count == 0
                ? new Dictionary<Guid, string>()
                : await db.Set<User>()
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(u => u.TenantId == tenantId && workerIds.Contains(u.Id))
                    .ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);

            workerSummaries = workerIds.Select(wid =>
            {
                var collected = dayCollections.FirstOrDefault(x => x.WorkerUserId == wid)?.Total ?? 0m;
                var verified = verifiedDeps.Where(d => d.WorkerUserId == wid).Sum(d => d.VerifiedAmount);
                var pending = pendingDeps.Where(d => d.WorkerUserId == wid).Sum(d => d.DeclaredDepositAmount);
                return new WorkerCashDaySummaryDto(
                    wid,
                    workerNames.TryGetValue(wid, out var name) ? name : string.Empty,
                    Money.Round2(collected),
                    Money.Round2(verified),
                    Money.Round2(pending),
                    workerCashInHandMap.TryGetValue(wid, out var cih) ? Money.Round2(cih) : 0m);
            }).OrderBy(w => w.WorkerName, StringComparer.OrdinalIgnoreCase).ToList();
        }

        // Internal transfers touching this branch on this date
        var transfers = await db.Set<InternalTransfer>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => t.TenantId == tenantId
                && t.TransferDate == date
                && (t.FromBranchId == branch.Id || t.ToBranchId == branch.Id))
            .OrderBy(t => t.CreatedAt)
            .ThenBy(t => t.Id)
            .ToListAsync(ct);

        var transferDtos = await CashHelper.MapTransferDtosAsync(db, tenantId, transfers, ct);
        decimal bankDepositsOut = Money.Round2(transferDtos
            .Where(t => t.FromBranchId == branch.Id
                && t.FromAccountType == FinancialAccountType.ShopCash
                && t.ToAccountType == FinancialAccountType.Bank)
            .Sum(t => t.Amount));

        // Pending stock discrepancies (#6)
        var pendingStock = await (
            from d in db.Set<PendingStockDiscrepancy>().IgnoreQueryFilters().AsNoTracking()
            join p in db.Set<Product>().IgnoreQueryFilters().AsNoTracking() on d.ProductId equals p.Id
            where d.TenantId == tenantId
                && d.BranchId == branch.Id
                && d.Status == StockDiscrepancyStatus.Pending
            orderby d.CreatedAt descending, d.Id
            select new PendingStockDiscrepancyItemDto(
                d.Id,
                d.SaleId,
                d.InvoiceNumber,
                d.ProductId,
                d.ProductVariantId,
                p.Name,
                d.RequestedQty,
                d.AvailableQtyBeforeSale,
                d.ShortageQty,
                d.IsOfflineSync,
                d.CreatedAt))
            .ToListAsync(ct);

        // Tenant-wide liability cash repayments — ONLY queried/returned if caller has liabilities:manage or Owner!
        // Excludes repayments already attributed to a ShopCash drawer (tracked directly in CashLiabilityRepaymentsOut).
        decimal? liabilityCashNote = null;
        if (canViewLiabilities)
        {
            var shopCashIds = await db.Set<FinancialAccount>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(a => a.TenantId == tenantId && a.AccountType == FinancialAccountType.ShopCash)
                .Select(a => a.Id)
                .ToListAsync(ct);

            var unattributedCashRepayments = await db.Set<LiabilityPayment>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(lp => lp.TenantId == tenantId
                    && lp.PaymentDate == date
                    && lp.PaymentMode == PaymentMode.Cash
                    && (!lp.PaymentAccountId.HasValue || !shopCashIds.Contains(lp.PaymentAccountId.Value)))
                .SumAsync(lp => (decimal?)lp.Amount, ct);

            if (unattributedCashRepayments is > 0m)
                liabilityCashNote = Money.Round2(unattributedCashRepayments.Value);
        }

        return new DayEndClosingReportDto(
            BranchId: branch.Id,
            BranchName: branch.Name,
            Date: date,
            SessionId: session?.Id,
            SessionStatus: session?.Status ?? "NotOpened",
            OpeningCash: Money.Round2(openingCash),
            GrossSalesRevenue: grossSalesRevenue,
            InvoiceCount: nonVoidedSales.Count,
            ReturnsRefundedAmount: returnsRefundedAmount,
            VoidedInvoiceCount: voidedSales.Count,
            VoidedSalesAmount: voidedSalesAmount,
            CreditGiven: creditGiven,
            CollectionsByMethod: collectionsByMethod,
            CustomerPaymentsReceived: collectionsByMethod.Total,
            SavingsDepositsCollected: savingsDeposits,
            SavingsWithdrawalsPaid: savingsWithdrawals,
            ExpensesTotal: expensesTotal,
            ExpensesCash: expensesCash,
            SupplierPaymentsTotal: supplierPaymentsTotal,
            SupplierPaymentsCash: supplierPaymentsCash,
            UnregisteredPurchasesTotal: unregTotal,
            UnregisteredPurchasesCash: unregCash,
            WorkerCashCollectedTotal: Money.Round2(workerSummaries.Sum(w => w.CollectionsRecorded)),
            WorkerCashDepositedVerified: Money.Round2(workerSummaries.Sum(w => w.DepositsVerified)),
            WorkerCashDepositedPending: Money.Round2(workerSummaries.Sum(w => w.DepositsPendingVerification)),
            WorkerCashSummary: workerSummaries,
            BankDepositsOut: bankDepositsOut,
            InternalTransfersIn: cashCalc.InternalTransfersIn,
            InternalTransfersOut: cashCalc.InternalTransfersOut,
            InternalTransfers: transferDtos,
            CashCalculation: cashCalc,
            ExpectedClosingCash: cashCalc.ExpectedClosingCash,
            CountedClosingCash: session?.CountedClosingCash,
            CashDiscrepancy: session?.DiscrepancyAmount,
            CashDiscrepancyReason: session?.DiscrepancyReason,
            PendingStockDiscrepancyCount: pendingStock.Count,
            PendingStockDiscrepancies: pendingStock,
            TenantWideLiabilityCashRepaymentsNote: liabilityCashNote);
    }

    private static async Task<HashSet<Guid>> LoadSaleIdsVoidedOnOrBeforeAsync(
        IReportingDbContext db,
        Guid tenantId,
        Guid branchId,
        DateTimeOffset endUtc,
        CancellationToken ct)
    {
        var ids = await db.Set<AuditLogEntry>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(a => a.TenantId == tenantId
                && a.BranchId == branchId
                && a.Action == "sale.voided"
                && a.EntityType == "Sale"
                && a.OccurredAt < endUtc)
            .Select(a => a.EntityId)
            .ToListAsync(ct);

        var result = new HashSet<Guid>();
        foreach (var raw in ids)
        {
            if (Guid.TryParse(raw, out var id))
                result.Add(id);
        }
        return result;
    }

    private static async Task<HashSet<Guid>> LoadAllAuditedVoidedSaleIdsAsync(
        IReportingDbContext db,
        Guid tenantId,
        Guid branchId,
        CancellationToken ct)
    {
        var ids = await db.Set<AuditLogEntry>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(a => a.TenantId == tenantId
                && a.BranchId == branchId
                && a.Action == "sale.voided"
                && a.EntityType == "Sale")
            .Select(a => a.EntityId)
            .ToListAsync(ct);

        var result = new HashSet<Guid>();
        foreach (var raw in ids)
        {
            if (Guid.TryParse(raw, out var id))
                result.Add(id);
        }
        return result;
    }

    private static decimal ParseRefundAmount(string? changesJson)
    {
        if (string.IsNullOrWhiteSpace(changesJson))
            return 0m;

        try
        {
            using var doc = JsonDocument.Parse(changesJson);
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (string.Equals(prop.Name, "refundAmount", StringComparison.OrdinalIgnoreCase))
                {
                    if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetDecimal(out var dec))
                        return dec;
                    if (prop.Value.ValueKind == JsonValueKind.String && decimal.TryParse(prop.Value.GetString(), out var parsed))
                        return parsed;
                }
            }
        }
        catch (JsonException)
        {
            return 0m;
        }

        return 0m;
    }
}
