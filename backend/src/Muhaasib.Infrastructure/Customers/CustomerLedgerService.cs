using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers;
using Muhaasib.Domain.Customers;
using Muhaasib.Infrastructure.Persistence;

namespace Muhaasib.Infrastructure.Customers;

public class CustomerLedgerService : ICustomerLedgerService
{
    private readonly MuhaasibDbContext _db;
    private readonly IAccessScope _scope;

    public CustomerLedgerService(MuhaasibDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task RecordInvoiceDebitAsync(Guid customerId, Guid saleId, decimal amount,
        Guid branchId, DateOnly entryDate, CancellationToken ct)
    {
        var entry = CustomerLedgerEntry.CreateDebit(_scope.TenantId, customerId, saleId,
            CustomerLedgerEntryType.Invoice, amount, branchId, entryDate, saleId.ToString());
        await _db.Set<CustomerLedgerEntry>().AddAsync(entry, ct);
    }

    public async Task RecordPaymentCreditAsync(Guid customerId, Guid saleId, decimal amount,
        Guid branchId, DateOnly entryDate, CancellationToken ct)
    {
        var entry = CustomerLedgerEntry.CreateCredit(_scope.TenantId, customerId, saleId,
            CustomerLedgerEntryType.Payment, amount, branchId, entryDate, saleId.ToString());
        await _db.Set<CustomerLedgerEntry>().AddAsync(entry, ct);
    }

    public async Task RecordAccountPaymentCreditAsync(Guid customerId, Guid accountPaymentId, decimal amount,
        Guid branchId, DateOnly entryDate, DateTimeOffset createdAt, CancellationToken ct)
    {
        var entry = CustomerLedgerEntry.CreateCredit(_scope.TenantId, customerId, null,
            CustomerLedgerEntryType.Payment, amount, branchId, entryDate, accountPaymentId.ToString(), createdAt);
        await _db.Set<CustomerLedgerEntry>().AddAsync(entry, ct);
    }

    public async Task RecordPaymentAllocationTransferAsync(Guid customerId, Guid allocationId, Guid? saleId,
        decimal amount, Guid sourceBranchId, Guid targetBranchId, DateOnly entryDate, DateTimeOffset createdAt,
        CancellationToken ct, Guid? customerUdhaariId = null)
    {
        if (sourceBranchId == targetBranchId)
        {
            return;
        }

        var refId = allocationId.ToString();
        var sourceDebit = CustomerLedgerEntry.CreateDebit(_scope.TenantId, customerId, null,
            CustomerLedgerEntryType.PaymentAllocation, amount, sourceBranchId, entryDate, refId, createdAt);
        var targetCredit = CustomerLedgerEntry.CreateCredit(_scope.TenantId, customerId, saleId,
            CustomerLedgerEntryType.PaymentAllocation, amount, targetBranchId, entryDate, refId, createdAt, customerUdhaariId);

        await _db.Set<CustomerLedgerEntry>().AddRangeAsync(new[] { sourceDebit, targetCredit }, ct);
    }

    public async Task RecordPaymentAllocationReversalTransferAsync(Guid customerId, Guid reversalId, Guid? saleId,
        decimal amount, Guid sourceBranchId, Guid targetBranchId, DateOnly entryDate, DateTimeOffset createdAt,
        CancellationToken ct, Guid? customerUdhaariId = null)
    {
        if (sourceBranchId == targetBranchId)
        {
            return;
        }

        // Inverse of RecordPaymentAllocationTransferAsync: restore credit on sourceBranch and remove credit on targetBranch.
        var refId = reversalId.ToString();
        var sourceCredit = CustomerLedgerEntry.CreateCredit(_scope.TenantId, customerId, null,
            CustomerLedgerEntryType.PaymentAllocation, amount, sourceBranchId, entryDate, refId, createdAt);
        var targetDebit = CustomerLedgerEntry.CreateDebit(_scope.TenantId, customerId, saleId,
            CustomerLedgerEntryType.PaymentAllocation, amount, targetBranchId, entryDate, refId, createdAt, customerUdhaariId);

        await _db.Set<CustomerLedgerEntry>().AddRangeAsync(new[] { sourceCredit, targetDebit }, ct);
    }

    public async Task RecordManualUdhaariDebitAsync(Guid customerId, Guid udhaariId, decimal amount,
        Guid branchId, DateOnly entryDate, DateTimeOffset createdAt, CancellationToken ct)
    {
        var entry = CustomerLedgerEntry.CreateDebit(_scope.TenantId, customerId, null,
            CustomerLedgerEntryType.ManualUdhaari, amount, branchId, entryDate, udhaariId.ToString(), createdAt, udhaariId);
        await _db.Set<CustomerLedgerEntry>().AddAsync(entry, ct);
    }

    public async Task RecordManualUdhaariReversalCreditAsync(Guid customerId, Guid udhaariId, decimal amount,
        Guid branchId, DateOnly entryDate, DateTimeOffset createdAt, string refId, CancellationToken ct)
    {
        var entry = CustomerLedgerEntry.CreateCredit(_scope.TenantId, customerId, null,
            CustomerLedgerEntryType.ManualUdhaariReversal, amount, branchId, entryDate, refId, createdAt, udhaariId);
        await _db.Set<CustomerLedgerEntry>().AddAsync(entry, ct);
    }

    public async Task RecordVoidReversalAsync(Guid customerId, Guid saleId, decimal amount,
        Guid branchId, DateOnly entryDate, CancellationToken ct)
    {
        var entry = CustomerLedgerEntry.CreateCredit(_scope.TenantId, customerId, saleId,
            CustomerLedgerEntryType.InvoiceVoid, amount, branchId, entryDate, saleId.ToString());
        await _db.Set<CustomerLedgerEntry>().AddAsync(entry, ct);
    }

    public async Task RecordRefundCreditAsync(Guid customerId, Guid saleId, decimal amount,
        Guid branchId, DateOnly entryDate, CancellationToken ct)
    {
        var entry = CustomerLedgerEntry.CreateCredit(_scope.TenantId, customerId, saleId,
            CustomerLedgerEntryType.Refund, amount, branchId, entryDate, saleId.ToString());
        await _db.Set<CustomerLedgerEntry>().AddAsync(entry, ct);
    }

    public async Task RecordRefundPayoutDebitAsync(Guid customerId, Guid saleId, decimal amount,
        Guid branchId, DateOnly entryDate, string refId, CancellationToken ct)
    {
        var entry = CustomerLedgerEntry.CreateDebit(_scope.TenantId, customerId, saleId,
            CustomerLedgerEntryType.Refund, amount, branchId, entryDate, refId);
        await _db.Set<CustomerLedgerEntry>().AddAsync(entry, ct);
    }

    public async Task<decimal> GetConsolidatedBalanceAsync(Guid customerId, CancellationToken ct)
    {
        // Tenant-global by design (Requirements §17.5) — deliberately bypasses branch query
        // filters, but stays strictly scoped to the caller's OWN tenant via the explicit
        // tenant_id predicate below. See P-506's documented two-query-pattern rule.
        var sums = await _db.Set<CustomerLedgerEntry>().IgnoreQueryFilters()
            .Where(e => e.TenantId == _scope.TenantId && e.CustomerId == customerId)
            .GroupBy(e => 1)
            .Select(g => new { Debit = g.Sum(e => e.Debit), Credit = g.Sum(e => e.Credit) })
            .FirstOrDefaultAsync(ct);

        if (sums is null) return 0m;
        return Math.Max(0m, sums.Debit - sums.Credit);
    }
}
