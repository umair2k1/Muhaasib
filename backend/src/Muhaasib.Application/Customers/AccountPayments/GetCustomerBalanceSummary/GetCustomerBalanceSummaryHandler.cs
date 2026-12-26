using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Customers.AccountPayments.GetCustomerBalanceSummary;

public class GetCustomerBalanceSummaryHandler
    : IRequestHandler<GetCustomerBalanceSummaryQuery, CustomerBalanceSummaryDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public GetCustomerBalanceSummaryHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<CustomerBalanceSummaryDto> Handle(
        GetCustomerBalanceSummaryQuery request,
        CancellationToken ct)
    {
        var customer = await CustomerPaymentAllocationHelper.LoadCustomerOrThrowAsync(_db, _scope, request.CustomerId, ct);

        // Tenant-global consolidated + per-shop balance summary (matching GetCreditBalance / P-506 pattern).
        var ledgerByBranch = await _db.Set<CustomerLedgerEntry>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.TenantId == _scope.TenantId && e.CustomerId == request.CustomerId && e.BranchId != null)
            .GroupBy(e => e.BranchId!.Value)
            .Select(g => new
            {
                BranchId = g.Key,
                Debits = g.Sum(e => e.Debit),
                Credits = g.Sum(e => e.Credit)
            })
            .ToListAsync(ct);

        var totalLedgerSums = await _db.Set<CustomerLedgerEntry>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.TenantId == _scope.TenantId && e.CustomerId == request.CustomerId)
            .GroupBy(e => 1)
            .Select(g => new { Debits = g.Sum(e => e.Debit), Credits = g.Sum(e => e.Credit) })
            .FirstOrDefaultAsync(ct);

        var unpaidSalesByBranch = await _db.Set<Sale>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(s => s.TenantId == _scope.TenantId
                && s.CustomerId == request.CustomerId
                && s.Status == SaleStatus.Active
                && InvoiceType.CompletedSaleTypes.Contains(s.InvoiceType))
            .GroupBy(s => s.BranchId)
            .Select(g => new
            {
                BranchId = g.Key,
                Unpaid = g.Sum(s => s.GrandTotal - s.AmountPaid - s.ExchangeCreditApplied)
            })
            .ToDictionaryAsync(x => x.BranchId, x => x.Unpaid, ct);

        var reversedUdhaariIds = _db.Set<CustomerUdhaariReversal>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(r => r.TenantId == _scope.TenantId && r.CustomerId == request.CustomerId)
            .Select(r => r.CustomerUdhaariId);

        var openUdhaariRows = await _db.Set<CustomerUdhaari>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(u => u.TenantId == _scope.TenantId
                && u.CustomerId == request.CustomerId
                && !reversedUdhaariIds.Contains(u.Id))
            .Select(u => new { u.Id, u.BranchId, u.Amount })
            .ToListAsync(ct);

        var udhaariAllocatedMap = await Customers.Udhaari.CustomerUdhaariPostingService.GetAllocatedTotalsByUdhaariIdsAsync(
            _db, _scope.TenantId, openUdhaariRows.Select(u => u.Id).ToList(), ct);

        var unpaidUdhaariByBranch = openUdhaariRows
            .GroupBy(u => u.BranchId)
            .ToDictionary(
                g => g.Key,
                g => g.Sum(u => Math.Max(0m, u.Amount - udhaariAllocatedMap.GetValueOrDefault(u.Id, 0m))));

        var paymentsByBranch = await _db.Set<CustomerAccountPayment>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(p => p.TenantId == _scope.TenantId && p.CustomerId == request.CustomerId)
            .GroupBy(p => p.BranchId)
            .Select(g => new { BranchId = g.Key, Total = g.Sum(p => p.Amount) })
            .ToDictionaryAsync(x => x.BranchId, x => x.Total, ct);

        // Allocations reduce the source (receiving) branch's unallocated payment pool;
        // linked reversals (e.g. from voided invoices) restore it.
        var allocationsBySourceBranch = await _db.Set<CustomerPaymentAllocation>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(a => a.TenantId == _scope.TenantId && a.CustomerId == request.CustomerId)
            .GroupBy(a => a.SourceBranchId)
            .Select(g => new { BranchId = g.Key, Total = g.Sum(a => a.Amount) })
            .ToDictionaryAsync(x => x.BranchId, x => x.Total, ct);

        var reversalsBySourceBranch = await _db.Set<CustomerPaymentAllocationReversal>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(r => r.TenantId == _scope.TenantId && r.CustomerId == request.CustomerId)
            .GroupBy(r => r.SourceBranchId)
            .Select(g => new { BranchId = g.Key, Total = g.Sum(r => r.Amount) })
            .ToDictionaryAsync(x => x.BranchId, x => x.Total, ct);

        var ledgerDict = ledgerByBranch.ToDictionary(x => x.BranchId);

        var allBranchIds = ledgerDict.Keys
            .Union(unpaidSalesByBranch.Keys)
            .Union(unpaidUdhaariByBranch.Keys)
            .Union(paymentsByBranch.Keys)
            .Union(allocationsBySourceBranch.Keys)
            .Union(reversalsBySourceBranch.Keys)
            .Distinct()
            .ToList();

        var branchNames = allBranchIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await _db.Set<Branch>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(b => b.TenantId == _scope.TenantId && allBranchIds.Contains(b.Id))
                .ToDictionaryAsync(b => b.Id, b => b.Name, ct);

        var branchBalances = allBranchIds
            .Select(branchId =>
            {
                var debits = ledgerDict.TryGetValue(branchId, out var l) ? l.Debits : 0m;
                var credits = l?.Credits ?? 0m;
                var net = debits - credits;
                var unpaid = unpaidSalesByBranch.GetValueOrDefault(branchId, 0m);
                var unpaidUdhaari = unpaidUdhaariByBranch.GetValueOrDefault(branchId, 0m);
                var unallocated = Math.Max(0m,
                    paymentsByBranch.GetValueOrDefault(branchId, 0m)
                    - allocationsBySourceBranch.GetValueOrDefault(branchId, 0m)
                    + reversalsBySourceBranch.GetValueOrDefault(branchId, 0m));

                return new CustomerBranchBalanceDto(
                    branchId,
                    branchNames.GetValueOrDefault(branchId, string.Empty),
                    debits,
                    credits,
                    net,
                    Math.Max(0m, net),
                    unpaid,
                    unallocated,
                    unpaidUdhaari);
            })
            .OrderBy(b => b.BranchName)
            .ThenBy(b => b.BranchId)
            .ToList();

        var totalDebits = totalLedgerSums?.Debits ?? 0m;
        var totalCredits = totalLedgerSums?.Credits ?? 0m;
        var netBalance = totalDebits - totalCredits;
        var outstandingBalance = Math.Max(0m, netBalance);
        var totalUnpaidBills = unpaidSalesByBranch.Values.Sum();
        var totalUnpaidUdhaari = unpaidUdhaariByBranch.Values.Sum();
        var totalUnallocated = Math.Max(0m,
            paymentsByBranch.Values.Sum()
            - allocationsBySourceBranch.Values.Sum()
            + reversalsBySourceBranch.Values.Sum());

        decimal? availableCredit = customer.CreditLimit is not null
            ? customer.CreditLimit.Value - outstandingBalance
            : null;
        var isOverLimit = customer.CreditLimit is not null && outstandingBalance > customer.CreditLimit.Value;
        var totalSavingsSettled = await _db.Set<CustomerLedgerEntry>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.TenantId == _scope.TenantId
                && e.CustomerId == request.CustomerId
                && e.EntryType == CustomerLedgerEntryType.SavingsSettlement)
            .SumAsync(e => (decimal?)e.Credit, ct) ?? 0m;

        var isReconciled = (totalUnpaidBills + totalUnpaidUdhaari - totalUnallocated - totalSavingsSettled) == netBalance;
        var globalDefault = await CreditLimitPolicySupport.LoadDefaultModeAsync(_db, _scope.TenantId, ct);
        var effectiveMode = CreditLimitBreachMode.ResolveEffective(customer.CreditLimitBreachMode, globalDefault);

        return new CustomerBalanceSummaryDto(
            request.CustomerId,
            totalDebits,
            totalCredits,
            netBalance,
            outstandingBalance,
            totalUnpaidBills,
            totalUnallocated,
            customer.CreditLimit,
            availableCredit,
            isOverLimit,
            isReconciled,
            branchBalances,
            customer.CreditLimitBreachMode,
            effectiveMode,
            totalSavingsSettled,
            totalUnpaidUdhaari);
    }
}
