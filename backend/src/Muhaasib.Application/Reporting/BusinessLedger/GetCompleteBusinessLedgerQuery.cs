using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.FinanceOps;
using Muhaasib.Domain.OpeningBalances;
using Muhaasib.Domain.Purchasing;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Savings;
using Muhaasib.Domain.Suppliers;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Domain.Wasooli;

namespace Muhaasib.Application.Reporting.BusinessLedger;

/// <summary>
/// Canonical classifications for the Complete Business Ledger (requirements §14.1, §14.2),
/// explicitly separating sales revenue, customer payments, savings deposits, loans/advances,
/// and internal transfers so they are never conflated or netted together.
/// </summary>
public static class BusinessLedgerClassification
{
    public const string SalesRevenue = "SALES_REVENUE";
    public const string SalesReversal = "SALES_REVERSAL";
    public const string CustomerPayment = "CUSTOMER_PAYMENT";
    public const string SavingsDeposit = "SAVINGS_DEPOSIT";
    public const string SavingsMovement = "SAVINGS_MOVEMENT";
    public const string LoanAdvance = "LOAN_ADVANCE";
    public const string InternalTransfer = "INTERNAL_TRANSFER";
    public const string Expense = "EXPENSE";
    public const string Purchase = "PURCHASE";
    public const string SupplierPayment = "SUPPLIER_PAYMENT";
    public const string SupplierReturn = "SUPPLIER_RETURN";
    public const string WorkerCash = "WORKER_CASH";
    public const string OpeningBalance = "OPENING_BALANCE";
    public const string AccountAdjustment = "ACCOUNT_ADJUSTMENT";

    public static readonly IReadOnlyList<string> Ordered = new[]
    {
        SalesRevenue,
        SalesReversal,
        CustomerPayment,
        SavingsDeposit,
        SavingsMovement,
        LoanAdvance,
        InternalTransfer,
        Expense,
        Purchase,
        SupplierPayment,
        SupplierReturn,
        WorkerCash,
        OpeningBalance,
        AccountAdjustment
    };

    public static readonly IReadOnlySet<string> All =
        new HashSet<string>(Ordered, StringComparer.OrdinalIgnoreCase);

    public static bool TryNormalize(string? value, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrWhiteSpace(value)) return false;
        var trimmed = value.Trim();
        foreach (var item in Ordered)
        {
            if (string.Equals(item, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                canonical = item;
                return true;
            }
        }
        return false;
    }

    public static string LabelFor(string classification) => classification switch
    {
        SalesRevenue => "Sales Revenue",
        SalesReversal => "Sales Void / Refund Reversal",
        CustomerPayment => "Customer Payment",
        SavingsDeposit => "Savings Deposit (Liability)",
        SavingsMovement => "Savings Redemption / Withdrawal / Transfer",
        LoanAdvance => "Loan / Employee Advance",
        InternalTransfer => "Internal Transfer",
        Expense => "Operating Expense",
        Purchase => "Inventory Purchase",
        SupplierPayment => "Supplier Payment",
        SupplierReturn => "Supplier Return Credit",
        WorkerCash => "Wasooli Worker Cash",
        OpeningBalance => "Opening Balance Migration",
        AccountAdjustment => "Account Adjustment",
        _ => classification
    };
}

public record GetCompleteBusinessLedgerQuery(
    DateOnly From,
    DateOnly To,
    Guid[]? BranchIds = null,
    string[]? Classifications = null)
    : IRequest<CompleteBusinessLedgerDto>, IReportingRequest;

public class GetCompleteBusinessLedgerValidator : AbstractValidator<GetCompleteBusinessLedgerQuery>
{
    public const int MaxRangeDays = 366;

    public GetCompleteBusinessLedgerValidator()
    {
        RuleFor(x => x.From)
            .LessThanOrEqualTo(x => x.To)
            .WithMessage("Start date must be on or before end date.");

        RuleFor(x => x)
            .Must(x => x.To.DayNumber - x.From.DayNumber < MaxRangeDays)
            .When(x => x.From <= x.To)
            .WithMessage($"Date range cannot exceed {MaxRangeDays} days.");

        RuleForEach(x => x.Classifications)
            .Must(c => BusinessLedgerClassification.TryNormalize(c, out _))
            .WithMessage((_, value) => $"Unknown ledger classification '{value}'.")
            .When(x => x.Classifications is { Length: > 0 });
    }
}

public record BusinessLedgerEntryDto(
    DateOnly EntryDate,
    DateTimeOffset OccurredAt,
    string Classification,
    string ClassificationLabel,
    string EntryType,
    string SourceModule,
    string ReferenceId,
    Guid? BranchId,
    string? BranchName,
    string Description,
    decimal Debit,
    decimal Credit,
    string? PaymentMode);

public record BusinessLedgerClassificationSummaryDto(
    string Classification,
    string Label,
    int EntryCount,
    decimal TotalDebit,
    decimal TotalCredit,
    decimal NetAmount,
    bool AffectsRevenue,
    bool IsSelfBalancing);

public record BusinessLedgerReconciliationDto(
    int TotalEntries,
    decimal GrandTotalDebit,
    decimal GrandTotalCredit,
    decimal NetMovement,
    bool IsClassificationTotalsReconciled,
    decimal InternalTransferDebit,
    decimal InternalTransferCredit,
    bool IsInternalTransfersBalanced,
    decimal SavingsTransferDebit,
    decimal SavingsTransferCredit,
    bool IsSavingsTransfersBalanced,
    decimal OpeningBalanceDebit,
    decimal OpeningBalanceCredit,
    bool IsOpeningBalancesBalanced,
    bool IsBalanced,
    decimal GrossSalesRevenue,
    decimal SalesReversals,
    decimal NetSalesRevenue,
    decimal CustomerPaymentsTotal,
    decimal SavingsDepositsTotal,
    decimal EmployeeAdvancesDisbursed,
    decimal EmployeeAdvancesRepaid,
    decimal LiabilityPaymentsTotal,
    decimal InternalTransfersTotal,
    decimal ExpensesTotal,
    decimal PurchasesTotal,
    decimal SupplierPaymentsTotal,
    decimal SupplierReturnsTotal);

public record CompleteBusinessLedgerDto(
    DateOnly From,
    DateOnly To,
    IReadOnlyList<BusinessLedgerEntryDto> Entries,
    IReadOnlyList<BusinessLedgerClassificationSummaryDto> ByClassification,
    BusinessLedgerReconciliationDto Reconciliation);

public class GetCompleteBusinessLedgerHandler : IRequestHandler<GetCompleteBusinessLedgerQuery, CompleteBusinessLedgerDto>
{
    private readonly IReportingDbContext _db;
    private readonly IAccessScope _scope;

    public GetCompleteBusinessLedgerHandler(IReportingDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<CompleteBusinessLedgerDto> Handle(GetCompleteBusinessLedgerQuery request, CancellationToken ct)
    {
        var tz = await ReportAggregationHelpers.ResolveTenantTimeZoneAsync(_db, _scope.TenantId, ct);
        var (startUtc, endUtc) = ReportAggregationHelpers.GetUtcDateRange(request.From, request.To, tz);
        var endExclusiveDate = request.To.AddDays(1);

        var branchMap = await _db.Set<Branch>()
            .AsNoTracking()
            .Where(b => b.TenantId == _scope.TenantId)
            .ToDictionaryAsync(b => b.Id, b => b.Name, ct);

        var explicitBranchFilter = request.BranchIds is { Length: > 0 };
        HashSet<Guid> allowedBranches;
        if (_scope.AllBranches)
        {
            allowedBranches = explicitBranchFilter
                ? request.BranchIds!.Where(branchMap.ContainsKey).ToHashSet()
                : branchMap.Keys.ToHashSet();
        }
        else
        {
            var scopedSet = _scope.BranchIds.ToHashSet();
            allowedBranches = explicitBranchFilter
                ? request.BranchIds!.Where(scopedSet.Contains).ToHashSet()
                : scopedSet;
        }

        // Only business-wide (BranchId == null) rows are visible to all-branches callers without an explicit branch filter.
        bool includeUnassignedBranchRows = _scope.AllBranches && !explicitBranchFilter;

        bool MatchesBranch(Guid? branchId)
            => branchId.HasValue
                ? allowedBranches.Contains(branchId.Value)
                : includeUnassignedBranchRows;

        HashSet<string>? classificationFilter = null;
        if (request.Classifications is { Length: > 0 })
        {
            classificationFilter = request.Classifications
                .Select(c => BusinessLedgerClassification.TryNormalize(c, out var canonical) ? canonical : c)
                .ToHashSet(StringComparer.Ordinal);
        }

        bool Wants(string classification)
            => classificationFilter is null || classificationFilter.Contains(classification);

        var entries = new List<BusinessLedgerEntryDto>();
        decimal savingsTransferDebit = 0m;
        decimal savingsTransferCredit = 0m;
        decimal employeeAdvancesDisbursed = 0m;
        decimal employeeAdvancesRepaid = 0m;
        decimal liabilityPaymentsTotal = 0m;

        string? BranchName(Guid? branchId)
            => branchId.HasValue && branchMap.TryGetValue(branchId.Value, out var name) ? name : null;

        void AddEntry(
            DateOnly entryDate,
            DateTimeOffset occurredAt,
            string classification,
            string entryType,
            string sourceModule,
            string referenceId,
            Guid? branchId,
            string description,
            decimal debit,
            decimal credit,
            string? paymentMode = null)
        {
            if (debit == 0m && credit == 0m) return;
            entries.Add(new BusinessLedgerEntryDto(
                EntryDate: entryDate,
                OccurredAt: occurredAt,
                Classification: classification,
                ClassificationLabel: BusinessLedgerClassification.LabelFor(classification),
                EntryType: entryType,
                SourceModule: sourceModule,
                ReferenceId: referenceId,
                BranchId: branchId,
                BranchName: BranchName(branchId),
                Description: description,
                Debit: debit,
                Credit: credit,
                PaymentMode: paymentMode));
        }

        // 1. Sales Revenue (all posted TaxInvoices — Credit side; voids/refunds appear separately as SALES_REVERSAL).
        if (Wants(BusinessLedgerClassification.SalesRevenue) || Wants(BusinessLedgerClassification.SalesReversal))
        {
            var sales = await _db.Set<Sale>().AsNoTracking()
                .Where(s => s.InvoiceType == InvoiceType.TaxInvoice
                         && s.SaleDate >= startUtc
                         && s.SaleDate < endUtc
                         && allowedBranches.Contains(s.BranchId))
                .Select(s => new
                {
                    s.Id,
                    s.BranchId,
                    s.CustomerId,
                    s.InvoiceNumber,
                    s.SaleDate,
                    s.CustomerName,
                    s.GrandTotal,
                    s.PaymentMode,
                    s.Status
                })
                .ToListAsync(ct);

            foreach (var s in sales)
            {
                var localDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(s.SaleDate, tz).DateTime);
                var customerLabel = string.IsNullOrWhiteSpace(s.CustomerName) ? "Walk-in" : s.CustomerName;

                if (Wants(BusinessLedgerClassification.SalesRevenue))
                {
                    AddEntry(
                        localDate, s.SaleDate,
                        BusinessLedgerClassification.SalesRevenue,
                        $"TaxInvoice ({s.Status})",
                        "Sales",
                        s.InvoiceNumber,
                        s.BranchId,
                        $"Invoice {s.InvoiceNumber} - {customerLabel}",
                        debit: 0m,
                        credit: s.GrandTotal,
                        paymentMode: s.PaymentMode);
                }

                // Walk-in voided invoices do not emit CustomerLedgerEntry InvoiceVoid rows; reflect their reversal here.
                if (Wants(BusinessLedgerClassification.SalesReversal)
                    && s.CustomerId is null
                    && s.Status == SaleStatus.Voided)
                {
                    AddEntry(
                        localDate, s.SaleDate,
                        BusinessLedgerClassification.SalesReversal,
                        CustomerLedgerEntryType.InvoiceVoid,
                        "Sales",
                        s.InvoiceNumber,
                        s.BranchId,
                        $"Walk-in invoice void reversal {s.InvoiceNumber}",
                        debit: s.GrandTotal,
                        credit: 0m);
                }
            }
        }

        // 2. Sales Void / Refund Reversals (Credit side of CustomerLedgerEntry for InvoiceVoid/Refund reverses revenue).
        if (Wants(BusinessLedgerClassification.SalesReversal))
        {
            var reversals = await _db.Set<CustomerLedgerEntry>().AsNoTracking()
                .Where(e => (e.EntryType == CustomerLedgerEntryType.InvoiceVoid
                          || e.EntryType == CustomerLedgerEntryType.Refund)
                         && e.Credit > 0m
                         && e.EntryDate >= request.From
                         && e.EntryDate < endExclusiveDate)
                .Select(e => new { e.Id, e.BranchId, e.EntryType, e.Credit, e.EntryDate, e.RefId, e.CreatedAt })
                .ToListAsync(ct);

            foreach (var r in reversals)
            {
                if (!MatchesBranch(r.BranchId)) continue;
                AddEntry(
                    r.EntryDate, r.CreatedAt,
                    BusinessLedgerClassification.SalesReversal,
                    r.EntryType,
                    "Sales",
                    r.RefId ?? r.Id.ToString(),
                    r.BranchId,
                    r.EntryType == CustomerLedgerEntryType.InvoiceVoid ? "Invoice void reversal" : "Sales refund reversal",
                    debit: r.Credit,
                    credit: 0m);
            }
        }

        // 3. Customer Payments (invoice payments + account-level receipts; allocations are excluded to avoid double-counting).
        if (Wants(BusinessLedgerClassification.CustomerPayment))
        {
            var salePayments = await (from cp in _db.Set<CustomerPayment>().AsNoTracking()
                                      join s in _db.Set<Sale>().AsNoTracking() on cp.SaleId equals s.Id
                                      where cp.PaymentDate >= request.From
                                         && cp.PaymentDate < endExclusiveDate
                                         && s.InvoiceType == InvoiceType.TaxInvoice
                                         && s.Status != SaleStatus.Voided
                                         && allowedBranches.Contains(s.BranchId)
                                      select new
                                      {
                                          cp.Id,
                                          s.BranchId,
                                          s.InvoiceNumber,
                                          s.CustomerName,
                                          cp.Amount,
                                          cp.PaymentMode,
                                          cp.PaymentDate,
                                          cp.CreatedAt
                                      })
                .ToListAsync(ct);

            foreach (var p in salePayments)
            {
                var customerLabel = string.IsNullOrWhiteSpace(p.CustomerName) ? "Walk-in" : p.CustomerName;
                AddEntry(
                    p.PaymentDate, p.CreatedAt,
                    BusinessLedgerClassification.CustomerPayment,
                    "InvoicePayment",
                    "Customers",
                    p.InvoiceNumber,
                    p.BranchId,
                    $"Payment for {p.InvoiceNumber} - {customerLabel}",
                    debit: p.Amount,
                    credit: 0m,
                    paymentMode: p.PaymentMode);
            }

            var accountPayments = await _db.Set<CustomerAccountPayment>().AsNoTracking()
                .Where(ap => ap.PaymentDate >= request.From
                          && ap.PaymentDate < endExclusiveDate
                          && allowedBranches.Contains(ap.BranchId))
                .Select(ap => new
                {
                    ap.Id,
                    ap.BranchId,
                    ap.Amount,
                    ap.PaymentMode,
                    ap.PaymentDate,
                    ap.Reference,
                    ap.CreatedAt
                })
                .ToListAsync(ct);

            foreach (var ap in accountPayments)
            {
                AddEntry(
                    ap.PaymentDate, ap.CreatedAt,
                    BusinessLedgerClassification.CustomerPayment,
                    "AccountPayment",
                    "Customers",
                    ap.Reference ?? ap.Id.ToString(),
                    ap.BranchId,
                    "Customer account payment received",
                    debit: ap.Amount,
                    credit: 0m,
                    paymentMode: ap.PaymentMode);
            }
        }

        // 4. Savings Deposits & Other Savings Movements (strictly distinct liability account; OpeningBalance read from journal).
        if (Wants(BusinessLedgerClassification.SavingsDeposit) || Wants(BusinessLedgerClassification.SavingsMovement))
        {
            var savingsEntries = await _db.Set<CustomerSavingsLedgerEntry>().AsNoTracking()
                .Where(e => e.EntryType != SavingsLedgerEntryType.OpeningBalance
                         && e.EntryDate >= request.From
                         && e.EntryDate < endExclusiveDate)
                .Select(e => new
                {
                    e.Id,
                    e.BranchId,
                    e.EntryType,
                    e.Debit,
                    e.Credit,
                    e.EntryDate,
                    e.PaymentMode,
                    e.Reference,
                    e.Notes,
                    e.CreatedAt
                })
                .ToListAsync(ct);

            foreach (var e in savingsEntries)
            {
                if (!MatchesBranch(e.BranchId)) continue;
                var classification = e.EntryType == SavingsLedgerEntryType.Deposit
                    ? BusinessLedgerClassification.SavingsDeposit
                    : BusinessLedgerClassification.SavingsMovement;

                if (e.EntryType is SavingsLedgerEntryType.TransferOut or SavingsLedgerEntryType.TransferIn)
                {
                    savingsTransferDebit += e.Debit;
                    savingsTransferCredit += e.Credit;
                }

                if (!Wants(classification)) continue;

                AddEntry(
                    e.EntryDate, e.CreatedAt,
                    classification,
                    e.EntryType,
                    "Savings",
                    e.Reference ?? e.Id.ToString(),
                    e.BranchId,
                    e.Notes ?? $"Savings {e.EntryType}",
                    debit: e.Debit,
                    credit: e.Credit,
                    paymentMode: e.PaymentMode);
            }
        }

        // 5. Loans & Employee Advances (distinct from expenses/payroll).
        if (Wants(BusinessLedgerClassification.LoanAdvance))
        {
            var advanceEntries = await _db.Set<EmployeeAdvanceLedgerEntry>().AsNoTracking()
                .Where(e => e.EntryDate >= request.From && e.EntryDate < endExclusiveDate)
                .Select(e => new
                {
                    e.Id,
                    e.BranchId,
                    e.EntryType,
                    e.Debit,
                    e.Credit,
                    e.EntryDate,
                    e.PaymentMode,
                    e.Reference,
                    e.Notes,
                    e.CreatedAt
                })
                .ToListAsync(ct);

            foreach (var e in advanceEntries)
            {
                if (!MatchesBranch(e.BranchId)) continue;
                if (e.EntryType == EmployeeAdvanceLedgerEntryType.Disbursement)
                    employeeAdvancesDisbursed += e.Debit;
                else if (e.EntryType == EmployeeAdvanceLedgerEntryType.DisbursementReversal)
                    employeeAdvancesDisbursed -= e.Credit;
                else if (e.EntryType is EmployeeAdvanceLedgerEntryType.Repayment or EmployeeAdvanceLedgerEntryType.SalaryDeduction)
                    employeeAdvancesRepaid += e.Credit;
                else if (e.EntryType == EmployeeAdvanceLedgerEntryType.RepaymentReversal)
                    employeeAdvancesRepaid -= e.Debit;

                AddEntry(
                    e.EntryDate, e.CreatedAt,
                    BusinessLedgerClassification.LoanAdvance,
                    $"EmployeeAdvance.{e.EntryType}",
                    "FinanceOps",
                    e.Reference ?? e.Id.ToString(),
                    e.BranchId,
                    e.Notes ?? $"Employee advance {e.EntryType}",
                    debit: e.Debit,
                    credit: e.Credit,
                    paymentMode: e.PaymentMode);
            }

            if (includeUnassignedBranchRows)
            {
                var liabilityPayments = await (from lp in _db.Set<LiabilityPayment>().AsNoTracking()
                                               join l in _db.Set<Liability>().AsNoTracking() on lp.LiabilityId equals l.Id
                                               where lp.PaymentDate >= request.From
                                                  && lp.PaymentDate < endExclusiveDate
                                               select new
                                               {
                                                   lp.Id,
                                                   l.Title,
                                                   l.Type,
                                                   lp.Amount,
                                                   lp.PaymentMode,
                                                   lp.PaymentDate,
                                                   lp.Notes,
                                                   lp.CreatedAt
                                               })
                    .ToListAsync(ct);

                foreach (var lp in liabilityPayments)
                {
                    liabilityPaymentsTotal += lp.Amount;
                    AddEntry(
                        lp.PaymentDate, lp.CreatedAt,
                        BusinessLedgerClassification.LoanAdvance,
                        $"LiabilityPayment.{lp.Type}",
                        "FinanceOps",
                        lp.Id.ToString(),
                        branchId: null,
                        description: lp.Notes ?? $"Liability payment: {lp.Title}",
                        debit: lp.Amount,
                        credit: 0m,
                        paymentMode: lp.PaymentMode);
                }
            }
        }

        // 6. Financial Account Internal Transfers & Adjustments
        // (PaymentIn/PaymentOut mirrors and OpeningBalance are intentionally excluded to prevent double-counting.)
        if (Wants(BusinessLedgerClassification.InternalTransfer) || Wants(BusinessLedgerClassification.AccountAdjustment))
        {
            var accountEntries = await _db.Set<FinancialAccountLedgerEntry>().AsNoTracking()
                .Where(e => e.EntryType != FinancialAccountLedgerEntryType.PaymentIn
                         && e.EntryType != FinancialAccountLedgerEntryType.PaymentOut
                         && e.EntryType != FinancialAccountLedgerEntryType.OpeningBalance
                         && e.EntryDate >= request.From
                         && e.EntryDate < endExclusiveDate)
                .Select(e => new
                {
                    e.Id,
                    e.BranchId,
                    e.EntryType,
                    e.Debit,
                    e.Credit,
                    e.EntryDate,
                    e.RefType,
                    e.RefId,
                    e.Notes,
                    e.CreatedAt
                })
                .ToListAsync(ct);

            foreach (var e in accountEntries)
            {
                if (!MatchesBranch(e.BranchId)) continue;
                var isTransfer = e.EntryType is FinancialAccountLedgerEntryType.TransferIn
                    or FinancialAccountLedgerEntryType.TransferOut
                    or FinancialAccountLedgerEntryType.TransferReversalIn
                    or FinancialAccountLedgerEntryType.TransferReversalOut;
                var classification = isTransfer
                    ? BusinessLedgerClassification.InternalTransfer
                    : BusinessLedgerClassification.AccountAdjustment;

                if (!Wants(classification)) continue;

                AddEntry(
                    e.EntryDate, e.CreatedAt,
                    classification,
                    e.EntryType,
                    "Cash",
                    e.RefId,
                    e.BranchId,
                    e.Notes ?? $"{e.RefType} {e.EntryType}",
                    debit: e.Debit,
                    credit: e.Credit);
            }
        }

        // 7. Operating Expenses.
        if (Wants(BusinessLedgerClassification.Expense))
        {
            var expenses = await _db.Set<Expense>().AsNoTracking()
                .Where(e => e.ExpenseDate >= request.From && e.ExpenseDate < endExclusiveDate)
                .Select(e => new
                {
                    e.Id,
                    e.BranchId,
                    e.Category,
                    e.Description,
                    e.Amount,
                    e.PaymentMode,
                    e.ExpenseDate,
                    e.CreatedAt
                })
                .ToListAsync(ct);

            foreach (var e in expenses)
            {
                if (!MatchesBranch(e.BranchId)) continue;
                AddEntry(
                    e.ExpenseDate, e.CreatedAt,
                    BusinessLedgerClassification.Expense,
                    e.Category,
                    "Expenses",
                    e.Id.ToString(),
                    e.BranchId,
                    e.Description,
                    debit: e.Amount,
                    credit: 0m,
                    paymentMode: e.PaymentMode);
            }
        }

        // 8. Inventory Purchases (landed cost).
        if (Wants(BusinessLedgerClassification.Purchase))
        {
            var purchases = await _db.Set<Purchase>().AsNoTracking()
                .Where(p => p.PurchaseDate >= request.From
                         && p.PurchaseDate < endExclusiveDate
                         && allowedBranches.Contains(p.BranchId))
                .Select(p => new
                {
                    p.Id,
                    p.BranchId,
                    p.SupplierInvoiceNo,
                    p.SupplierName,
                    p.DocumentClassification,
                    p.TotalLandedCost,
                    p.TotalAmount,
                    p.PaymentMode,
                    p.PurchaseDate,
                    p.CreatedAt
                })
                .ToListAsync(ct);

            foreach (var p in purchases)
            {
                var amount = p.TotalLandedCost > 0m ? p.TotalLandedCost : p.TotalAmount;
                AddEntry(
                    p.PurchaseDate, p.CreatedAt,
                    BusinessLedgerClassification.Purchase,
                    p.DocumentClassification,
                    "Purchasing",
                    p.SupplierInvoiceNo ?? p.Id.ToString(),
                    p.BranchId,
                    $"Purchase - {p.SupplierName ?? "Supplier"} ({p.DocumentClassification})",
                    debit: amount,
                    credit: 0m,
                    paymentMode: p.PaymentMode);
            }
        }

        // 9. Supplier Payments.
        if (Wants(BusinessLedgerClassification.SupplierPayment))
        {
            var supplierPayments = await _db.Set<SupplierTransaction>().AsNoTracking()
                .Where(st => st.Type == SupplierTransactionType.Payment
                          && st.TxnDate >= request.From
                          && st.TxnDate < endExclusiveDate)
                .Select(st => new
                {
                    st.Id,
                    st.BranchId,
                    st.Amount,
                    st.PaymentMode,
                    st.ReferenceNo,
                    st.TxnDate,
                    st.Notes,
                    st.CreatedAt
                })
                .ToListAsync(ct);

            foreach (var sp in supplierPayments)
            {
                if (!MatchesBranch(sp.BranchId)) continue;
                AddEntry(
                    sp.TxnDate, sp.CreatedAt,
                    BusinessLedgerClassification.SupplierPayment,
                    "Payment",
                    "Suppliers",
                    sp.ReferenceNo ?? sp.Id.ToString(),
                    sp.BranchId,
                    sp.Notes ?? "Supplier payment",
                    debit: sp.Amount,
                    credit: 0m,
                    paymentMode: sp.PaymentMode);
            }
        }

        // 10. Supplier Returns.
        if (Wants(BusinessLedgerClassification.SupplierReturn))
        {
            var supplierReturns = await _db.Set<SupplierReturn>().AsNoTracking()
                .Where(sr => sr.ReturnDate >= request.From
                          && sr.ReturnDate < endExclusiveDate
                          && allowedBranches.Contains(sr.BranchId))
                .Select(sr => new
                {
                    sr.Id,
                    sr.BranchId,
                    sr.ReturnNumber,
                    sr.SettlementType,
                    sr.TotalAmount,
                    sr.ReturnDate,
                    sr.Reason,
                    sr.CreatedAt
                })
                .ToListAsync(ct);

            foreach (var sr in supplierReturns)
            {
                AddEntry(
                    sr.ReturnDate, sr.CreatedAt,
                    BusinessLedgerClassification.SupplierReturn,
                    sr.SettlementType,
                    "Suppliers",
                    sr.ReturnNumber,
                    sr.BranchId,
                    sr.Reason ?? $"Supplier return {sr.ReturnNumber}",
                    debit: 0m,
                    credit: sr.TotalAmount);
            }
        }

        // 11. Wasooli Worker Cash-in-Hand (excluding OpeningBalance, which lives in OpeningBalanceJournalEntry).
        if (Wants(BusinessLedgerClassification.WorkerCash))
        {
            var workerCash = await _db.Set<WorkerCashLedgerEntry>().AsNoTracking()
                .Where(w => w.EntryType != WorkerCashLedgerEntryType.OpeningBalance
                         && w.EntryDate >= request.From
                         && w.EntryDate < endExclusiveDate
                         && allowedBranches.Contains(w.BranchId))
                .Select(w => new
                {
                    w.Id,
                    w.BranchId,
                    w.EntryType,
                    w.Debit,
                    w.Credit,
                    w.EntryDate,
                    w.RefId,
                    w.CreatedAt
                })
                .ToListAsync(ct);

            foreach (var w in workerCash)
            {
                AddEntry(
                    w.EntryDate, w.CreatedAt,
                    BusinessLedgerClassification.WorkerCash,
                    w.EntryType,
                    "Wasooli",
                    w.RefId,
                    w.BranchId,
                    $"Worker cash {w.EntryType}",
                    debit: w.Debit,
                    credit: w.Credit);
            }
        }

        // 12. Opening Balance Migration Journal (authoritative balanced double-entry pairs).
        if (Wants(BusinessLedgerClassification.OpeningBalance))
        {
            var openingEntries = await _db.Set<OpeningBalanceJournalEntry>().AsNoTracking()
                .Where(o => o.EntryDate >= request.From && o.EntryDate < endExclusiveDate)
                .Select(o => new
                {
                    o.Id,
                    o.BranchId,
                    o.Category,
                    o.AccountCode,
                    o.AccountName,
                    o.Debit,
                    o.Credit,
                    o.EntryDate,
                    o.SubLedgerRefId,
                    o.Notes,
                    o.CreatedAt
                })
                .ToListAsync(ct);

            foreach (var o in openingEntries)
            {
                if (!MatchesBranch(o.BranchId)) continue;
                AddEntry(
                    o.EntryDate, o.CreatedAt,
                    BusinessLedgerClassification.OpeningBalance,
                    $"{o.Category}:{o.AccountCode}",
                    "OpeningBalances",
                    o.SubLedgerRefId,
                    o.BranchId,
                    o.Notes ?? $"{o.AccountName} ({o.Category})",
                    debit: o.Debit,
                    credit: o.Credit);
            }
        }

        var orderedEntries = entries
            .OrderBy(e => e.EntryDate)
            .ThenBy(e => e.OccurredAt)
            .ThenBy(e => e.Classification, StringComparer.Ordinal)
            .ThenBy(e => e.ReferenceId, StringComparer.Ordinal)
            .ToList();

        var grouped = orderedEntries
            .GroupBy(e => e.Classification)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        var byClassification = BusinessLedgerClassification.Ordered
            .Where(c => classificationFilter is null || classificationFilter.Contains(c))
            .Select(c =>
            {
                var rows = grouped.GetValueOrDefault(c);
                var debit = rows?.Sum(r => r.Debit) ?? 0m;
                var credit = rows?.Sum(r => r.Credit) ?? 0m;
                var count = rows?.Count ?? 0;
                return new BusinessLedgerClassificationSummaryDto(
                    Classification: c,
                    Label: BusinessLedgerClassification.LabelFor(c),
                    EntryCount: count,
                    TotalDebit: debit,
                    TotalCredit: credit,
                    NetAmount: debit - credit,
                    AffectsRevenue: c is BusinessLedgerClassification.SalesRevenue or BusinessLedgerClassification.SalesReversal,
                    IsSelfBalancing: c is BusinessLedgerClassification.InternalTransfer or BusinessLedgerClassification.OpeningBalance);
            })
            .ToList();

        var summaryByClass = byClassification.ToDictionary(s => s.Classification, StringComparer.Ordinal);

        var entryTotalDebit = orderedEntries.Sum(e => e.Debit);
        var entryTotalCredit = orderedEntries.Sum(e => e.Credit);
        var summaryTotalDebit = byClassification.Sum(s => s.TotalDebit);
        var summaryTotalCredit = byClassification.Sum(s => s.TotalCredit);
        var summaryTotalCount = byClassification.Sum(s => s.EntryCount);

        var isClassificationReconciled =
            entryTotalDebit == summaryTotalDebit
            && entryTotalCredit == summaryTotalCredit
            && orderedEntries.Count == summaryTotalCount;

        var transferDebit = summaryByClass.GetValueOrDefault(BusinessLedgerClassification.InternalTransfer)?.TotalDebit ?? 0m;
        var transferCredit = summaryByClass.GetValueOrDefault(BusinessLedgerClassification.InternalTransfer)?.TotalCredit ?? 0m;
        var openingDebit = summaryByClass.GetValueOrDefault(BusinessLedgerClassification.OpeningBalance)?.TotalDebit ?? 0m;
        var openingCredit = summaryByClass.GetValueOrDefault(BusinessLedgerClassification.OpeningBalance)?.TotalCredit ?? 0m;

        var isInternalTransfersBalanced = transferDebit == transferCredit;
        var isSavingsTransfersBalanced = savingsTransferDebit == savingsTransferCredit;
        var isOpeningBalancesBalanced = openingDebit == openingCredit;

        var grossSales = summaryByClass.GetValueOrDefault(BusinessLedgerClassification.SalesRevenue)?.TotalCredit ?? 0m;
        var salesReversals = summaryByClass.GetValueOrDefault(BusinessLedgerClassification.SalesReversal)?.TotalDebit ?? 0m;
        var customerPaymentsTotal = summaryByClass.GetValueOrDefault(BusinessLedgerClassification.CustomerPayment)?.TotalDebit ?? 0m;
        var savingsDepositsTotal = summaryByClass.GetValueOrDefault(BusinessLedgerClassification.SavingsDeposit)?.TotalCredit ?? 0m;
        var expensesTotal = summaryByClass.GetValueOrDefault(BusinessLedgerClassification.Expense)?.TotalDebit ?? 0m;
        var purchasesTotal = summaryByClass.GetValueOrDefault(BusinessLedgerClassification.Purchase)?.TotalDebit ?? 0m;
        var supplierPaymentsTotal = summaryByClass.GetValueOrDefault(BusinessLedgerClassification.SupplierPayment)?.TotalDebit ?? 0m;
        var supplierReturnsTotal = summaryByClass.GetValueOrDefault(BusinessLedgerClassification.SupplierReturn)?.TotalCredit ?? 0m;

        var reconciliation = new BusinessLedgerReconciliationDto(
            TotalEntries: orderedEntries.Count,
            GrandTotalDebit: entryTotalDebit,
            GrandTotalCredit: entryTotalCredit,
            NetMovement: entryTotalDebit - entryTotalCredit,
            IsClassificationTotalsReconciled: isClassificationReconciled,
            InternalTransferDebit: transferDebit,
            InternalTransferCredit: transferCredit,
            IsInternalTransfersBalanced: isInternalTransfersBalanced,
            SavingsTransferDebit: savingsTransferDebit,
            SavingsTransferCredit: savingsTransferCredit,
            IsSavingsTransfersBalanced: isSavingsTransfersBalanced,
            OpeningBalanceDebit: openingDebit,
            OpeningBalanceCredit: openingCredit,
            IsOpeningBalancesBalanced: isOpeningBalancesBalanced,
            IsBalanced: isClassificationReconciled
                     && isInternalTransfersBalanced
                     && isSavingsTransfersBalanced
                     && isOpeningBalancesBalanced,
            GrossSalesRevenue: grossSales,
            SalesReversals: salesReversals,
            NetSalesRevenue: grossSales - salesReversals,
            CustomerPaymentsTotal: customerPaymentsTotal,
            SavingsDepositsTotal: savingsDepositsTotal,
            EmployeeAdvancesDisbursed: employeeAdvancesDisbursed,
            EmployeeAdvancesRepaid: employeeAdvancesRepaid,
            LiabilityPaymentsTotal: liabilityPaymentsTotal,
            InternalTransfersTotal: transferDebit,
            ExpensesTotal: expensesTotal,
            PurchasesTotal: purchasesTotal,
            SupplierPaymentsTotal: supplierPaymentsTotal,
            SupplierReturnsTotal: supplierReturnsTotal);

        return new CompleteBusinessLedgerDto(
            From: request.From,
            To: request.To,
            Entries: orderedEntries,
            ByClassification: byClassification,
            Reconciliation: reconciliation);
    }
}
