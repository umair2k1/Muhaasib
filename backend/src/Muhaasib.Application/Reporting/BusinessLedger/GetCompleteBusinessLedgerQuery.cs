using System.Text.Json;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Cash;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.FinanceOps;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.OpeningBalances;
using Muhaasib.Domain.Platform;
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
    public const string ManualUdhaari = "MANUAL_UDHAARI";

    public static readonly IReadOnlyList<string> Ordered = new[]
    {
        SalesRevenue,
        SalesReversal,
        CustomerPayment,
        ManualUdhaari,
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
        ManualUdhaari => "Standalone Customer Udhaari (Non-Revenue)",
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
    decimal SupplierReturnsTotal,
    decimal ManualUdhaariUnitemizedTotal = 0m,
    decimal ManualUdhaariCashGivenTotal = 0m,
    decimal ManualUdhaariReversalsTotal = 0m);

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

        // Enforce live DB FinanceOps read authorization matching source modules:
        // - Expense rows require Owner or expenses:manage
        // - Employee advance rows require live Owner status
        // - Liability payment rows require Owner or liabilities:manage
        var isLiveOwner = await _db.Set<UserRoleAssignment>().IgnoreQueryFilters().AsNoTracking()
            .Join(_db.Set<Role>().IgnoreQueryFilters().AsNoTracking(),
                ura => ura.RoleId,
                r => r.Id,
                (ura, r) => new { ura.UserId, r.TenantId, r.IsOwner })
            .AnyAsync(x => x.TenantId == _scope.TenantId && x.UserId == _scope.UserId && x.IsOwner, ct);

        var canViewExpenses = isLiveOwner || await CashHelper.HasLiveOwnerOrPermissionAsync(
            _db, _scope.TenantId, _scope.UserId, PermissionCatalog.ExpensesManage, ct);
        var canViewLiabilities = isLiveOwner || await CashHelper.HasLiveOwnerOrPermissionAsync(
            _db, _scope.TenantId, _scope.UserId, PermissionCatalog.LiabilitiesManage, ct);
        var canViewEmployeeAdvances = isLiveOwner;

        if (classificationFilter is not null)
        {
            if (classificationFilter.Contains(BusinessLedgerClassification.Expense) && !canViewExpenses)
                throw new DomainException("forbidden", "You do not have permission to view expense ledger postings.");
            if (classificationFilter.Contains(BusinessLedgerClassification.LoanAdvance)
                && !canViewEmployeeAdvances && !canViewLiabilities)
                throw new DomainException("forbidden", "You do not have permission to view loan or employee advance ledger postings.");
        }

        bool Wants(string classification)
            => classificationFilter is null || classificationFilter.Contains(classification);

        var entries = new List<BusinessLedgerEntryDto>();
        decimal savingsTransferDebit = 0m;
        decimal savingsTransferCredit = 0m;
        decimal employeeAdvancesDisbursed = 0m;
        decimal employeeAdvancesRepaid = 0m;
        decimal liabilityPaymentsTotal = 0m;
        decimal manualUdhaariUnitemizedTotal = 0m;
        decimal manualUdhaariCashGivenTotal = 0m;
        decimal manualUdhaariReversalsTotal = 0m;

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

        // 1. Sales Revenue (all posted TaxInvoices — Credit side; voids/refunds appear separately as SALES_REVERSAL on event date).
        if (Wants(BusinessLedgerClassification.SalesRevenue))
        {
            var sales = await _db.Set<Sale>().AsNoTracking()
                .Where(s => InvoiceType.CompletedSaleTypes.Contains(s.InvoiceType)
                         && s.SaleDate >= startUtc
                         && s.SaleDate < endUtc
                         && allowedBranches.Contains(s.BranchId))
                .Select(s => new
                {
                    s.Id,
                    s.BranchId,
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
        }

        // 2. Sales Void / Refund / Exchange Reversals.
        // - Named-customer reversals come from CustomerLedgerEntry (InvoiceVoid / Refund credits).
        // - Walk-in voids & refunds come from authoritative AuditLogEntry event timestamps (no duplicate with CustomerLedgerEntry).
        // - Walk-in exchanges come from SaleExchange event timestamps.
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

            // Walk-in void and refund events attributed to event date (OccurredAt converted to tenant IST date).
            var walkInAuditEvents = await _db.Set<AuditLogEntry>().AsNoTracking()
                .Where(a => a.EntityType == "Sale"
                         && (a.Action == "sale.voided" || a.Action == "sale.refunded")
                         && a.OccurredAt >= startUtc
                         && a.OccurredAt < endUtc)
                .Select(a => new { a.Id, a.BranchId, a.Action, a.EntityId, a.ChangesJson, a.OccurredAt })
                .ToListAsync(ct);

            var auditSaleIds = new List<Guid>();
            foreach (var ev in walkInAuditEvents)
            {
                if (Guid.TryParse(ev.EntityId, out var sid))
                    auditSaleIds.Add(sid);
            }

            var walkInExchanges = await _db.Set<SaleExchange>().AsNoTracking()
                .Where(ex => ex.CreatedAt >= startUtc
                          && ex.CreatedAt < endUtc
                          && allowedBranches.Contains(ex.BranchId))
                .Select(ex => new { ex.Id, ex.OriginalSaleId, ex.BranchId, ex.ReturnAmount, ex.Reason, ex.CreatedAt })
                .ToListAsync(ct);

            var candidateWalkInIds = auditSaleIds
                .Concat(walkInExchanges.Select(ex => ex.OriginalSaleId))
                .Distinct()
                .ToList();

            var walkInSales = candidateWalkInIds.Count == 0
                ? new Dictionary<Guid, WalkInSaleInfo>()
                : await _db.Set<Sale>().AsNoTracking()
                    .Where(s => candidateWalkInIds.Contains(s.Id)
                             && s.CustomerId == null
                             && InvoiceType.CompletedSaleTypes.Contains(s.InvoiceType)
                             && allowedBranches.Contains(s.BranchId))
                    .ToDictionaryAsync(
                        s => s.Id,
                        s => new WalkInSaleInfo(s.BranchId, s.InvoiceNumber, s.GrandTotal),
                        ct);

            foreach (var ev in walkInAuditEvents)
            {
                if (!Guid.TryParse(ev.EntityId, out var saleId)) continue;
                if (!walkInSales.TryGetValue(saleId, out var ws)) continue;
                if (!MatchesBranch(ws.BranchId)) continue;

                var eventDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(ev.OccurredAt, tz).DateTime);
                if (ev.Action == "sale.voided")
                {
                    var amount = TryReadDecimalProperty(ev.ChangesJson, "GrandTotal") ?? ws.GrandTotal;
                    if (amount > 0m)
                    {
                        AddEntry(
                            eventDate, ev.OccurredAt,
                            BusinessLedgerClassification.SalesReversal,
                            CustomerLedgerEntryType.InvoiceVoid,
                            "Sales",
                            ws.InvoiceNumber,
                            ws.BranchId,
                            $"Walk-in invoice void reversal {ws.InvoiceNumber}",
                            debit: amount,
                            credit: 0m);
                    }
                }
                else if (ev.Action == "sale.refunded")
                {
                    var refundAmount = TryReadDecimalProperty(ev.ChangesJson, "RefundAmount");
                    if (refundAmount is > 0m)
                    {
                        AddEntry(
                            eventDate, ev.OccurredAt,
                            BusinessLedgerClassification.SalesReversal,
                            CustomerLedgerEntryType.Refund,
                            "Sales",
                            ws.InvoiceNumber,
                            ws.BranchId,
                            $"Walk-in sales refund {ws.InvoiceNumber}",
                            debit: refundAmount.Value,
                            credit: 0m);
                    }
                }
            }

            foreach (var ex in walkInExchanges)
            {
                if (!walkInSales.TryGetValue(ex.OriginalSaleId, out var ws)) continue;
                if (!MatchesBranch(ws.BranchId)) continue;
                var eventDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(ex.CreatedAt, tz).DateTime);
                AddEntry(
                    eventDate, ex.CreatedAt,
                    BusinessLedgerClassification.SalesReversal,
                    "ExchangeReturn",
                    "Sales",
                    ws.InvoiceNumber,
                    ws.BranchId,
                    $"Walk-in exchange return {ws.InvoiceNumber} - {ex.Reason}",
                    debit: ex.ReturnAmount,
                    credit: 0m);
            }
        }

        // 3. Customer Payments (invoice payments + account-level receipts; allocations are excluded to avoid double-counting).
        // Receipts of subsequently voided invoices are preserved on their original PaymentDate because voids do not reverse CustomerPayment rows.
        if (Wants(BusinessLedgerClassification.CustomerPayment))
        {
            var salePayments = await (from cp in _db.Set<CustomerPayment>().AsNoTracking()
                                      join s in _db.Set<Sale>().AsNoTracking() on cp.SaleId equals s.Id
                                      where cp.PaymentDate >= request.From
                                         && cp.PaymentDate < endExclusiveDate
                                         && InvoiceType.CompletedSaleTypes.Contains(s.InvoiceType)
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

        // 5. Loans & Employee Advances (distinct from expenses/payroll, gated by source module permissions).
        if (Wants(BusinessLedgerClassification.LoanAdvance))
        {
            if (canViewEmployeeAdvances)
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
            }

            if (canViewLiabilities)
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

                // Attribute liability payments to the branch on their PaymentOut mirror when paid from a branch account.
                var lpRefIds = liabilityPayments.Select(lp => lp.Id.ToString()).ToList();
                var lpBranchByRefId = lpRefIds.Count == 0
                    ? new Dictionary<string, Guid?>(StringComparer.Ordinal)
                    : await _db.Set<FinancialAccountLedgerEntry>().AsNoTracking()
                        .Where(e => e.RefType == "LiabilityPayment"
                                 && e.EntryType == FinancialAccountLedgerEntryType.PaymentOut
                                 && lpRefIds.Contains(e.RefId))
                        .GroupBy(e => e.RefId)
                        .Select(g => new { RefId = g.Key, BranchId = g.Select(x => x.BranchId).FirstOrDefault() })
                        .ToDictionaryAsync(x => x.RefId, x => x.BranchId, StringComparer.Ordinal, ct);

                foreach (var lp in liabilityPayments)
                {
                    var effectiveBranchId = lpBranchByRefId.TryGetValue(lp.Id.ToString(), out var mirrorBranchId)
                        ? mirrorBranchId
                        : null;
                    if (!MatchesBranch(effectiveBranchId)) continue;

                    liabilityPaymentsTotal += lp.Amount;
                    AddEntry(
                        lp.PaymentDate, lp.CreatedAt,
                        BusinessLedgerClassification.LoanAdvance,
                        $"LiabilityPayment.{lp.Type}",
                        "FinanceOps",
                        lp.Id.ToString(),
                        effectiveBranchId,
                        lp.Notes ?? $"Liability payment: {lp.Title}",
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

        // 7. Operating Expenses (gated by expenses:manage or Owner).
        if (Wants(BusinessLedgerClassification.Expense) && canViewExpenses)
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
            var purchases = await _db.Set<PurchaseInvoice>().AsNoTracking()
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

        // 12b. Standalone Customer Udhaari & Reversals (explicitly separate from Sales Revenue and Opening Balances).
        if (Wants(BusinessLedgerClassification.ManualUdhaari))
        {
            var udhaariRows = await _db.Set<CustomerUdhaari>().AsNoTracking()
                .Where(u => u.EntryDate >= request.From
                         && u.EntryDate < endExclusiveDate
                         && allowedBranches.Contains(u.BranchId))
                .Select(u => new
                {
                    u.Id,
                    u.BranchId,
                    u.UdhaariNumber,
                    u.UdhaariType,
                    u.Amount,
                    u.EntryDate,
                    u.PaymentMode,
                    u.Notes,
                    u.CreatedAt
                })
                .ToListAsync(ct);

            foreach (var u in udhaariRows)
            {
                if (u.UdhaariType == CustomerUdhaariType.CashGiven)
                    manualUdhaariCashGivenTotal += u.Amount;
                else
                    manualUdhaariUnitemizedTotal += u.Amount;

                AddEntry(
                    u.EntryDate, u.CreatedAt,
                    BusinessLedgerClassification.ManualUdhaari,
                    $"ManualUdhaari.{u.UdhaariType}",
                    "Customers",
                    u.UdhaariNumber,
                    u.BranchId,
                    u.Notes,
                    debit: u.Amount,
                    credit: 0m,
                    paymentMode: u.PaymentMode);
            }

            var reversalRows = await (
                from r in _db.Set<CustomerUdhaariReversal>().AsNoTracking()
                join u in _db.Set<CustomerUdhaari>().AsNoTracking() on r.CustomerUdhaariId equals u.Id
                where r.ReversalDate >= request.From
                   && r.ReversalDate < endExclusiveDate
                   && allowedBranches.Contains(r.BranchId)
                select new
                {
                    r.Id,
                    r.BranchId,
                    u.UdhaariNumber,
                    u.UdhaariType,
                    u.PaymentMode,
                    r.Amount,
                    r.ReversalDate,
                    r.Reason,
                    r.ReversedAt
                })
                .ToListAsync(ct);

            foreach (var r in reversalRows)
            {
                manualUdhaariReversalsTotal += r.Amount;
                AddEntry(
                    r.ReversalDate, r.ReversedAt,
                    BusinessLedgerClassification.ManualUdhaari,
                    $"ManualUdhaariReversal.{r.UdhaariType}",
                    "Customers",
                    r.UdhaariNumber,
                    r.BranchId,
                    $"Reversal: {r.Reason}",
                    debit: 0m,
                    credit: r.Amount,
                    paymentMode: r.PaymentMode);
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
            SupplierReturnsTotal: supplierReturnsTotal,
            ManualUdhaariUnitemizedTotal: manualUdhaariUnitemizedTotal,
            ManualUdhaariCashGivenTotal: manualUdhaariCashGivenTotal,
            ManualUdhaariReversalsTotal: manualUdhaariReversalsTotal);

        return new CompleteBusinessLedgerDto(
            From: request.From,
            To: request.To,
            Entries: orderedEntries,
            ByClassification: byClassification,
            Reconciliation: reconciliation);
    }

    private sealed record WalkInSaleInfo(Guid BranchId, string InvoiceNumber, decimal GrandTotal);

    private static decimal? TryReadDecimalProperty(string? json, string propertyName)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (!string.Equals(prop.Name, propertyName, StringComparison.OrdinalIgnoreCase)) continue;
                if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetDecimal(out var dec))
                    return dec;
                if (prop.Value.ValueKind == JsonValueKind.String
                    && decimal.TryParse(prop.Value.GetString(), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var parsed))
                    return parsed;
            }
        }
        catch (JsonException)
        {
            return null;
        }
        return null;
    }
}
