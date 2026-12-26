using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Application.Reporting.CustomerOutstanding;

/// <summary>
/// First-class tenant-wide (or branch-scoped) customer outstanding report (requirements §14.1).
/// Reconciles ledger balances, unpaid bills, unallocated payments, and savings settlements
/// using the exact same formula as <c>GetCustomerBalanceSummaryHandler</c>.
/// </summary>
public record GetCustomerOutstandingReportQuery(
    Guid? BranchId = null,
    bool IncludeZeroBalance = false,
    string? Search = null)
    : IRequest<CustomerOutstandingReportDto>, IReportingRequest;

public class GetCustomerOutstandingReportValidator : AbstractValidator<GetCustomerOutstandingReportQuery>
{
    public const int MaxSearchLength = 200;

    public GetCustomerOutstandingReportValidator()
    {
        RuleFor(x => x.Search)
            .Cascade(CascadeMode.Stop)
            .Must(s => !Customer.ContainsInvalidCharacters(s!))
            .WithErrorCode("invalid_customer_search")
            .WithMessage("Search term contains invalid characters.")
            .Must(s => s!.Trim().Length <= MaxSearchLength)
            .WithErrorCode("invalid_customer_search")
            .WithMessage($"Search term must be {MaxSearchLength} characters or fewer.")
            .When(x => x.Search is not null);
    }
}

public record CustomerOutstandingRowDto(
    Guid CustomerId,
    string CustomerName,
    string? Phone,
    decimal TotalDebits,
    decimal TotalCredits,
    decimal NetBalance,
    decimal OutstandingBalance,
    decimal UnpaidBillsBalance,
    decimal UnallocatedPayments,
    decimal SavingsSettledAmount,
    decimal? CreditLimit,
    decimal? AvailableCredit,
    bool IsOverLimit,
    bool IsReconciled,
    decimal UnpaidUdhaariBalance = 0m);

public record CustomerOutstandingReportDto(
    Guid? BranchId,
    int TotalCustomers,
    int CustomersWithOutstanding,
    int OverLimitCustomers,
    decimal TotalOutstandingBalance,
    decimal TotalUnpaidBillsBalance,
    decimal TotalUnallocatedPayments,
    decimal TotalSavingsSettled,
    IReadOnlyList<CustomerOutstandingRowDto> Customers,
    decimal TotalUnpaidUdhaariBalance = 0m);

public class GetCustomerOutstandingReportHandler
    : IRequestHandler<GetCustomerOutstandingReportQuery, CustomerOutstandingReportDto>
{
    private readonly IReportingDbContext _db;
    private readonly IAccessScope _scope;

    public GetCustomerOutstandingReportHandler(IReportingDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<CustomerOutstandingReportDto> Handle(GetCustomerOutstandingReportQuery request, CancellationToken ct)
    {
        if (request.BranchId.HasValue && !_scope.AllBranches && !_scope.BranchIds.Contains(request.BranchId.Value))
            throw new DomainException("forbidden", "You do not have access to this branch.");

        var allowedBranches = request.BranchId.HasValue
            ? new HashSet<Guid> { request.BranchId.Value }
            : _scope.AllBranches
                ? null
                : _scope.BranchIds.ToHashSet();

        var customersQuery = _db.Set<Customer>().AsNoTracking()
            .Where(c => c.TenantId == _scope.TenantId);

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var term = request.Search.Trim().ToLowerInvariant();
            customersQuery = customersQuery.Where(c =>
                c.Name.ToLower().Contains(term)
                || (c.Phone != null && c.Phone.ToLower().Contains(term)));
        }

        var customers = await customersQuery
            .OrderBy(c => c.Name)
            .ThenBy(c => c.Id)
            .Select(c => new { c.Id, c.Name, c.Phone, c.CreditLimit })
            .ToListAsync(ct);

        if (customers.Count == 0)
        {
            return new CustomerOutstandingReportDto(
                request.BranchId, 0, 0, 0, 0m, 0m, 0m, 0m,
                Array.Empty<CustomerOutstandingRowDto>());
        }

        var customerIds = customers.Select(c => c.Id).ToList();

        var ledgerQuery = _db.Set<CustomerLedgerEntry>()
            .AsNoTracking()
            .Where(e => customerIds.Contains(e.CustomerId));

        if (allowedBranches is not null)
        {
            ledgerQuery = ledgerQuery.Where(e => e.BranchId.HasValue && allowedBranches.Contains(e.BranchId.Value));
        }

        var ledgerSums = await ledgerQuery
            .GroupBy(e => e.CustomerId)
            .Select(g => new
            {
                CustomerId = g.Key,
                Debits = g.Sum(e => e.Debit),
                Credits = g.Sum(e => e.Credit),
                SavingsSettled = g.Where(e => e.EntryType == CustomerLedgerEntryType.SavingsSettlement).Sum(e => e.Credit)
            })
            .ToDictionaryAsync(x => x.CustomerId, ct);

        var salesQuery = _db.Set<Sale>()
            .AsNoTracking()
            .Where(s => s.CustomerId.HasValue
                     && customerIds.Contains(s.CustomerId.Value)
                     && s.Status == SaleStatus.Active
                     && InvoiceType.CompletedSaleTypes.Contains(s.InvoiceType));

        if (allowedBranches is not null)
        {
            salesQuery = salesQuery.Where(s => allowedBranches.Contains(s.BranchId));
        }

        var unpaidByCustomer = await salesQuery
            .GroupBy(s => s.CustomerId!.Value)
            .Select(g => new
            {
                CustomerId = g.Key,
                Unpaid = g.Sum(s => s.GrandTotal - s.AmountPaid - s.ExchangeCreditApplied)
            })
            .ToDictionaryAsync(x => x.CustomerId, x => x.Unpaid, ct);

        var reversedUdhaariIds = _db.Set<CustomerUdhaariReversal>()
            .AsNoTracking()
            .Where(r => customerIds.Contains(r.CustomerId))
            .Select(r => r.CustomerUdhaariId);

        var udhaariQuery = _db.Set<CustomerUdhaari>()
            .AsNoTracking()
            .Where(u => customerIds.Contains(u.CustomerId) && !reversedUdhaariIds.Contains(u.Id));
        if (allowedBranches is not null)
        {
            udhaariQuery = udhaariQuery.Where(u => allowedBranches.Contains(u.BranchId));
        }

        var openUdhaariRows = await udhaariQuery
            .Select(u => new { u.Id, u.CustomerId, u.Amount })
            .ToListAsync(ct);

        var openUdhaariIds = openUdhaariRows.Select(u => u.Id).ToList();
        var udhaariGrossAlloc = openUdhaariIds.Count == 0
            ? new Dictionary<Guid, decimal>()
            : await _db.Set<CustomerPaymentAllocation>()
                .AsNoTracking()
                .Where(a => a.CustomerUdhaariId != null && openUdhaariIds.Contains(a.CustomerUdhaariId.Value))
                .GroupBy(a => a.CustomerUdhaariId!.Value)
                .Select(g => new { UdhaariId = g.Key, Total = g.Sum(a => a.Amount) })
                .ToDictionaryAsync(x => x.UdhaariId, x => x.Total, ct);

        var udhaariRevAlloc = openUdhaariIds.Count == 0
            ? new Dictionary<Guid, decimal>()
            : await _db.Set<CustomerPaymentAllocationReversal>()
                .AsNoTracking()
                .Where(r => r.CustomerUdhaariId != null && openUdhaariIds.Contains(r.CustomerUdhaariId.Value))
                .GroupBy(r => r.CustomerUdhaariId!.Value)
                .Select(g => new { UdhaariId = g.Key, Total = g.Sum(r => r.Amount) })
                .ToDictionaryAsync(x => x.UdhaariId, x => x.Total, ct);

        var unpaidUdhaariByCustomer = openUdhaariRows
            .GroupBy(u => u.CustomerId)
            .ToDictionary(
                g => g.Key,
                g => g.Sum(u => Math.Max(0m, u.Amount - Math.Max(0m,
                    udhaariGrossAlloc.GetValueOrDefault(u.Id, 0m) - udhaariRevAlloc.GetValueOrDefault(u.Id, 0m)))));

        var paymentsQuery = _db.Set<CustomerAccountPayment>()
            .AsNoTracking()
            .Where(p => customerIds.Contains(p.CustomerId));
        var allocsQuery = _db.Set<CustomerPaymentAllocation>()
            .AsNoTracking()
            .Where(a => customerIds.Contains(a.CustomerId));
        var reversalsQuery = _db.Set<CustomerPaymentAllocationReversal>()
            .AsNoTracking()
            .Where(r => customerIds.Contains(r.CustomerId));

        if (allowedBranches is not null)
        {
            paymentsQuery = paymentsQuery.Where(p => allowedBranches.Contains(p.BranchId));
            allocsQuery = allocsQuery.Where(a => allowedBranches.Contains(a.SourceBranchId));
            reversalsQuery = reversalsQuery.Where(r => allowedBranches.Contains(r.SourceBranchId));
        }

        var paymentsByCustomer = await paymentsQuery
            .GroupBy(p => p.CustomerId)
            .Select(g => new { CustomerId = g.Key, Total = g.Sum(p => p.Amount) })
            .ToDictionaryAsync(x => x.CustomerId, x => x.Total, ct);

        var allocsByCustomer = await allocsQuery
            .GroupBy(a => a.CustomerId)
            .Select(g => new { CustomerId = g.Key, Total = g.Sum(a => a.Amount) })
            .ToDictionaryAsync(x => x.CustomerId, x => x.Total, ct);

        var reversalsByCustomer = await reversalsQuery
            .GroupBy(r => r.CustomerId)
            .Select(g => new { CustomerId = g.Key, Total = g.Sum(r => r.Amount) })
            .ToDictionaryAsync(x => x.CustomerId, x => x.Total, ct);

        var rows = new List<CustomerOutstandingRowDto>();
        foreach (var c in customers)
        {
            var debits = ledgerSums.TryGetValue(c.Id, out var ls) ? ls.Debits : 0m;
            var credits = ls?.Credits ?? 0m;
            var savingsSettled = ls?.SavingsSettled ?? 0m;
            var net = debits - credits;
            var outstanding = Math.Max(0m, net);
            var unpaid = unpaidByCustomer.GetValueOrDefault(c.Id);
            var unpaidUdhaari = unpaidUdhaariByCustomer.GetValueOrDefault(c.Id);
            var unallocated = Math.Max(0m,
                paymentsByCustomer.GetValueOrDefault(c.Id)
                - allocsByCustomer.GetValueOrDefault(c.Id)
                + reversalsByCustomer.GetValueOrDefault(c.Id));

            if (!request.IncludeZeroBalance && outstanding == 0m && unpaid == 0m && unpaidUdhaari == 0m && unallocated == 0m && net == 0m)
                continue;

            decimal? availableCredit = c.CreditLimit.HasValue ? c.CreditLimit.Value - outstanding : null;
            var isOverLimit = c.CreditLimit.HasValue && outstanding > c.CreditLimit.Value;
            // Branch-filtered views can have cross-branch allocations; reconciliation check is exact for tenant-wide and single-branch views.
            var isReconciled = (unpaid + unpaidUdhaari - unallocated - savingsSettled) == net;

            rows.Add(new CustomerOutstandingRowDto(
                CustomerId: c.Id,
                CustomerName: c.Name,
                Phone: c.Phone,
                TotalDebits: debits,
                TotalCredits: credits,
                NetBalance: net,
                OutstandingBalance: outstanding,
                UnpaidBillsBalance: unpaid,
                UnallocatedPayments: unallocated,
                SavingsSettledAmount: savingsSettled,
                CreditLimit: c.CreditLimit,
                AvailableCredit: availableCredit,
                IsOverLimit: isOverLimit,
                IsReconciled: isReconciled,
                UnpaidUdhaariBalance: unpaidUdhaari));
        }

        var ordered = rows
            .OrderByDescending(r => r.OutstandingBalance)
            .ThenBy(r => r.CustomerName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new CustomerOutstandingReportDto(
            BranchId: request.BranchId,
            TotalCustomers: ordered.Count,
            CustomersWithOutstanding: ordered.Count(r => r.OutstandingBalance > 0m),
            OverLimitCustomers: ordered.Count(r => r.IsOverLimit),
            TotalOutstandingBalance: ordered.Sum(r => r.OutstandingBalance),
            TotalUnpaidBillsBalance: ordered.Sum(r => r.UnpaidBillsBalance),
            TotalUnallocatedPayments: ordered.Sum(r => r.UnallocatedPayments),
            TotalSavingsSettled: ordered.Sum(r => r.SavingsSettledAmount),
            Customers: ordered,
            TotalUnpaidUdhaariBalance: ordered.Sum(r => r.UnpaidUdhaariBalance));
    }
}
