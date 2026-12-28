using System.Diagnostics.Metrics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Suppliers;
using Muhaasib.Infrastructure.Persistence;

namespace Muhaasib.Infrastructure.Jobs;

public class ReconciliationJob
{
    private static readonly Meter ReconciliationMeter = new("Muhaasib.Reconciliation", "1.0.0");
    private static readonly Counter<int> DriftCounter = ReconciliationMeter.CreateCounter<int>(
        "reconciliation_drift_total", "count", "Total reconciliation drift events detected");

    private readonly MuhaasibDbContext _db;
    private readonly ITenantJobRunner _jobRunner;
    private readonly ILogger<ReconciliationJob> _logger;

    public ReconciliationJob(
        MuhaasibDbContext db,
        ITenantJobRunner jobRunner,
        ILogger<ReconciliationJob> logger)
    {
        _db = db;
        _jobRunner = jobRunner;
        _logger = logger;
    }

    public async Task RunAsync(string? correlationId, CancellationToken ct)
    {
        var effectiveCorrelationId = string.IsNullOrWhiteSpace(correlationId)
            ? Guid.NewGuid().ToString("D")
            : correlationId;
        using (Serilog.Context.LogContext.PushProperty("CorrelationId", effectiveCorrelationId))
        {
            var tenants = await _db.Tenants.IgnoreQueryFilters().AsNoTracking().Where(t => t.IsActive).ToListAsync(ct);
            foreach (var tenant in tenants)
            {
                try
                {
                    await _jobRunner.RunAsync(tenant.Id, async (sp, token) =>
                    {
                        var correlationAccessor = sp.GetRequiredService<ICorrelationContextAccessor>();
                        correlationAccessor.CorrelationId = effectiveCorrelationId;

                        var scopedDb = sp.GetRequiredService<MuhaasibDbContext>();
                        var audit = sp.GetRequiredService<IAuditWriter>();

                        var branches = await scopedDb.Branches.IgnoreQueryFilters().AsNoTracking()
                            .Where(b => b.TenantId == tenant.Id)
                            .ToListAsync(token);

                        foreach (var branch in branches)
                        {
                            await ReconcileStockAsync(tenant.Id, branch.Id, scopedDb, audit, token); // Sweep 1
                        }

                        await ReconcileSalePaymentsAsync(tenant.Id, scopedDb, audit, token);    // Sweep 2
                        await ReconcileCustomerRevenueAsync(tenant.Id, scopedDb, audit, token); // Sweep 3
                        await ReconcileCustomerCreditAsync(tenant.Id, scopedDb, audit, token);  // Sweep 4
                        await ReconcileSupplierPayablesAsync(tenant.Id, scopedDb, audit, token);// Sweep 5

                        await scopedDb.SaveChangesAsync(token);
                    }, ct);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Reconciliation failed for tenant {TenantId}. Continuing with remaining tenants.", tenant.Id);
                }
            }
        }
    }

    public async Task ReconcileStockAsync(Guid tenantId, Guid branchId, MuhaasibDbContext db, IAuditWriter audit, CancellationToken ct)
    {
        // Sweep 1: branch_inventory.stock_qty == SUM(inventory_movements.qty_delta) per (product, variant, branch)
        var inventories = await db.BranchInventories.IgnoreQueryFilters().AsNoTracking()
            .Where(bi => bi.TenantId == tenantId && bi.BranchId == branchId)
            .ToListAsync(ct);

        var movementSumsList = await db.InventoryMovements.IgnoreQueryFilters().AsNoTracking()
            .Where(im => im.TenantId == tenantId && im.BranchId == branchId)
            .GroupBy(im => new { im.ProductId, im.ProductVariantId })
            .Select(g => new { g.Key.ProductId, g.Key.ProductVariantId, TotalDelta = g.Sum(im => im.QtyDelta) })
            .ToListAsync(ct);

        var movementSums = movementSumsList.ToDictionary(
            x => (x.ProductId, x.ProductVariantId),
            x => x.TotalDelta);

        foreach (var inv in inventories)
        {
            var expectedStock = movementSums.TryGetValue((inv.ProductId, inv.ProductVariantId), out var sum) ? sum : 0m;
            if (inv.StockQty != expectedStock)
            {
                DriftCounter.Add(1,
                    new KeyValuePair<string, object?>("tenant_id", tenantId.ToString()),
                    new KeyValuePair<string, object?>("sweep", "stock_consistency"));

                await audit.WriteAsync(branchId, "reconciliation.drift_detected", "BranchInventory", inv.Id.ToString(),
                    new
                    {
                        sweep = "stock_consistency",
                        productId = inv.ProductId,
                        productVariantId = inv.ProductVariantId,
                        branchId = inv.BranchId,
                        expected = expectedStock,
                        actual = inv.StockQty
                    }, ct);
            }
        }
    }

    public async Task ReconcileSalePaymentsAsync(Guid tenantId, MuhaasibDbContext db, IAuditWriter audit, CancellationToken ct)
    {
        // Sweep 2: sales.amount_paid == SUM(customer_payments.amount) + SUM(customer_payment_allocations.amount)
        //          - SUM(customer_payment_allocation_reversals.amount) per sale
        var sales = await db.Sales.IgnoreQueryFilters().AsNoTracking()
            .Where(s => s.TenantId == tenantId)
            .ToListAsync(ct);

        var paymentSums = await db.CustomerPayments.IgnoreQueryFilters().AsNoTracking()
            .Where(cp => cp.TenantId == tenantId)
            .GroupBy(cp => cp.SaleId)
            .Select(g => new { SaleId = g.Key, TotalPaid = g.Sum(cp => cp.Amount) })
            .ToDictionaryAsync(x => x.SaleId, x => x.TotalPaid, ct);

        var allocationSums = await db.CustomerPaymentAllocations.IgnoreQueryFilters().AsNoTracking()
            .Where(a => a.TenantId == tenantId && a.SaleId != null)
            .GroupBy(a => a.SaleId!.Value)
            .Select(g => new { SaleId = g.Key, TotalAllocated = g.Sum(a => a.Amount) })
            .ToDictionaryAsync(x => x.SaleId, x => x.TotalAllocated, ct);

        var allocationReversalSums = await db.CustomerPaymentAllocationReversals.IgnoreQueryFilters().AsNoTracking()
            .Where(r => r.TenantId == tenantId && r.SaleId != null)
            .GroupBy(r => r.SaleId!.Value)
            .Select(g => new { SaleId = g.Key, TotalReversed = g.Sum(r => r.Amount) })
            .ToDictionaryAsync(x => x.SaleId, x => x.TotalReversed, ct);

        foreach (var sale in sales)
        {
            // VoidSaleHandler and LinkedSaleRefundExecutor append CustomerPaymentAllocationReversal
            // rows to release account payments without mutating historical sale.AmountPaid.
            var reversals = sale.Status == SaleStatus.Active
                ? allocationReversalSums.GetValueOrDefault(sale.Id, 0m)
                : 0m;
            var expectedAmountPaid =
                paymentSums.GetValueOrDefault(sale.Id, 0m) +
                allocationSums.GetValueOrDefault(sale.Id, 0m) -
                reversals;
            if (sale.AmountPaid != expectedAmountPaid)
            {
                DriftCounter.Add(1,
                    new KeyValuePair<string, object?>("tenant_id", tenantId.ToString()),
                    new KeyValuePair<string, object?>("sweep", "sale_payment_consistency"));

                await audit.WriteAsync(sale.BranchId, "reconciliation.drift_detected", "Sale", sale.Id.ToString(),
                    new
                    {
                        sweep = "sale_payment_consistency",
                        saleId = sale.Id,
                        expected = expectedAmountPaid,
                        actual = sale.AmountPaid
                    }, ct);
            }
        }
    }

    public async Task ReconcileCustomerRevenueAsync(Guid tenantId, MuhaasibDbContext db, IAuditWriter audit, CancellationToken ct)
    {
        // Sweep 3: customers.total_purchases == SUM(sales.grand_total WHERE status='Active') per customer
        var customers = await db.Customers.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.TenantId == tenantId)
            .ToListAsync(ct);

        var activeSalesSums = await db.Sales.IgnoreQueryFilters().AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.CustomerId != null && s.Status == SaleStatus.Active)
            .GroupBy(s => s.CustomerId!.Value)
            .Select(g => new { CustomerId = g.Key, TotalRevenue = g.Sum(s => s.GrandTotal) })
            .ToDictionaryAsync(x => x.CustomerId, x => x.TotalRevenue, ct);

        foreach (var customer in customers)
        {
            var expectedRevenue = activeSalesSums.TryGetValue(customer.Id, out var sum) ? sum : 0m;
            if (customer.TotalPurchases != expectedRevenue)
            {
                DriftCounter.Add(1,
                    new KeyValuePair<string, object?>("tenant_id", tenantId.ToString()),
                    new KeyValuePair<string, object?>("sweep", "customer_revenue_consistency"));

                await audit.WriteAsync(null, "reconciliation.drift_detected", "Customer", customer.Id.ToString(),
                    new
                    {
                        sweep = "customer_revenue_consistency",
                        customerId = customer.Id,
                        expected = expectedRevenue,
                        actual = customer.TotalPurchases
                    }, ct);
            }
        }
    }

    public async Task ReconcileCustomerCreditAsync(Guid tenantId, MuhaasibDbContext db, IAuditWriter audit, CancellationToken ct)
    {
        // Sweep 4: SUM(sales unpaid on active tax invoices) + SUM(unpaid non-reversed udhaari)
        //          - SUM(unallocated customer_account_payments)
        //          == SUM(customer_ledger_entries.debit - customer_ledger_entries.credit) per customer
        var customers = await db.Customers.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.TenantId == tenantId)
            .ToListAsync(ct);

        var salesUnpaidSums = await db.Sales.IgnoreQueryFilters().AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.CustomerId != null && s.Status == SaleStatus.Active && InvoiceType.CompletedSaleTypes.Contains(s.InvoiceType))
            .GroupBy(s => s.CustomerId!.Value)
            .Select(g => new { CustomerId = g.Key, UnpaidSales = g.Sum(s => s.GrandTotal - s.AmountPaid - s.ExchangeCreditApplied) })
            .ToDictionaryAsync(x => x.CustomerId, x => x.UnpaidSales, ct);

        var reversedUdhaariIds = db.CustomerUdhaariReversals.IgnoreQueryFilters().AsNoTracking()
            .Where(r => r.TenantId == tenantId)
            .Select(r => r.CustomerUdhaariId);

        var openUdhaariGross = await db.CustomerUdhaari.IgnoreQueryFilters().AsNoTracking()
            .Where(u => u.TenantId == tenantId && !reversedUdhaariIds.Contains(u.Id))
            .GroupBy(u => u.CustomerId)
            .Select(g => new { CustomerId = g.Key, Total = g.Sum(u => u.Amount) })
            .ToDictionaryAsync(x => x.CustomerId, x => x.Total, ct);

        var udhaariAllocationSums = await db.CustomerPaymentAllocations.IgnoreQueryFilters().AsNoTracking()
            .Where(a => a.TenantId == tenantId && a.CustomerUdhaariId != null)
            .GroupBy(a => a.CustomerId)
            .Select(g => new { CustomerId = g.Key, Total = g.Sum(a => a.Amount) })
            .ToDictionaryAsync(x => x.CustomerId, x => x.Total, ct);

        var udhaariAllocationReversalSums = await db.CustomerPaymentAllocationReversals.IgnoreQueryFilters().AsNoTracking()
            .Where(r => r.TenantId == tenantId && r.CustomerUdhaariId != null)
            .GroupBy(r => r.CustomerId)
            .Select(g => new { CustomerId = g.Key, Total = g.Sum(r => r.Amount) })
            .ToDictionaryAsync(x => x.CustomerId, x => x.Total, ct);

        var accountPaymentSums = await db.CustomerAccountPayments.IgnoreQueryFilters().AsNoTracking()
            .Where(p => p.TenantId == tenantId)
            .GroupBy(p => p.CustomerId)
            .Select(g => new { CustomerId = g.Key, Total = g.Sum(p => p.Amount) })
            .ToDictionaryAsync(x => x.CustomerId, x => x.Total, ct);

        var allocationSums = await db.CustomerPaymentAllocations.IgnoreQueryFilters().AsNoTracking()
            .Where(a => a.TenantId == tenantId)
            .GroupBy(a => a.CustomerId)
            .Select(g => new { CustomerId = g.Key, Total = g.Sum(a => a.Amount) })
            .ToDictionaryAsync(x => x.CustomerId, x => x.Total, ct);

        var allocationReversalSums = await db.CustomerPaymentAllocationReversals.IgnoreQueryFilters().AsNoTracking()
            .Where(r => r.TenantId == tenantId)
            .GroupBy(r => r.CustomerId)
            .Select(g => new { CustomerId = g.Key, Total = g.Sum(r => r.Amount) })
            .ToDictionaryAsync(x => x.CustomerId, x => x.Total, ct);

        var ledgerSums = await db.CustomerLedgerEntries.IgnoreQueryFilters().AsNoTracking()
            .Where(cle => cle.TenantId == tenantId)
            .GroupBy(cle => cle.CustomerId)
            .Select(g => new { CustomerId = g.Key, NetBalance = g.Sum(cle => cle.Debit - cle.Credit) })
            .ToDictionaryAsync(x => x.CustomerId, x => x.NetBalance, ct);

        foreach (var customer in customers)
        {
            var unpaidSales = salesUnpaidSums.GetValueOrDefault(customer.Id, 0m);
            var unpaidUdhaari = openUdhaariGross.GetValueOrDefault(customer.Id, 0m)
                - udhaariAllocationSums.GetValueOrDefault(customer.Id, 0m)
                + udhaariAllocationReversalSums.GetValueOrDefault(customer.Id, 0m);
            var unallocated = accountPaymentSums.GetValueOrDefault(customer.Id, 0m)
                - allocationSums.GetValueOrDefault(customer.Id, 0m)
                + allocationReversalSums.GetValueOrDefault(customer.Id, 0m);
            var expectedCredit = unpaidSales + unpaidUdhaari - unallocated;
            var actualLedgerCredit = ledgerSums.GetValueOrDefault(customer.Id, 0m);

            if (expectedCredit != actualLedgerCredit)
            {
                DriftCounter.Add(1,
                    new KeyValuePair<string, object?>("tenant_id", tenantId.ToString()),
                    new KeyValuePair<string, object?>("sweep", "customer_credit_consistency"));

                await audit.WriteAsync(null, "reconciliation.drift_detected", "Customer", customer.Id.ToString(),
                    new
                    {
                        sweep = "customer_credit_consistency",
                        customerId = customer.Id,
                        expected = expectedCredit,
                        actual = actualLedgerCredit
                    }, ct);
            }
        }
    }

    public async Task ReconcileSupplierPayablesAsync(Guid tenantId, MuhaasibDbContext db, IAuditWriter audit, CancellationToken ct)
    {
        // Sweep 5: derived supplier payable == SUM(supplier_ledger_entries.credit - debit) per supplier.
        // Derived = bills (purchase invoices + unmatched standalone Bill txns)
        //         + opening balances (OpeningBalance txns + migration OpeningBalance entries with non-null RefId)
        //         - payments (Payment txns)
        //         - non-cash supplier returns (PayableDeduction / PendingCredit).
        // Signed (not clamped to 0) so supplier advances/overpayments reconcile cleanly.
        var suppliers = await db.Suppliers.IgnoreQueryFilters().AsNoTracking()
            .Where(s => s.TenantId == tenantId)
            .ToListAsync(ct);

        var purchaseInvoices = await db.PurchaseInvoices.IgnoreQueryFilters().AsNoTracking()
            .Where(pi => pi.TenantId == tenantId && pi.SupplierId != null)
            .Select(pi => new { SupplierId = pi.SupplierId!.Value, pi.PurchaseDate, pi.TotalAmount })
            .ToListAsync(ct);

        var billTxns = await db.SupplierTransactions.IgnoreQueryFilters().AsNoTracking()
            .Where(st => st.TenantId == tenantId && st.Type == SupplierTransactionType.Bill)
            .Select(st => new { st.SupplierId, st.TxnDate, st.Amount })
            .ToListAsync(ct);

        var openingTxnSums = await db.SupplierTransactions.IgnoreQueryFilters().AsNoTracking()
            .Where(st => st.TenantId == tenantId && st.Type == SupplierTransactionType.OpeningBalance)
            .GroupBy(st => st.SupplierId)
            .Select(g => new { SupplierId = g.Key, Total = g.Sum(st => st.Amount) })
            .ToDictionaryAsync(x => x.SupplierId, x => x.Total, ct);

        // Migration opening balances post directly to supplier_ledger_entries with non-null RefId (no SupplierTransaction row).
        var migrationOpeningSums = await db.SupplierLedgerEntries.IgnoreQueryFilters().AsNoTracking()
            .Where(sle => sle.TenantId == tenantId && sle.EntryType == SupplierLedgerEntryType.OpeningBalance && sle.RefId != null)
            .GroupBy(sle => sle.SupplierId)
            .Select(g => new { SupplierId = g.Key, Total = g.Sum(sle => sle.Credit - sle.Debit) })
            .ToDictionaryAsync(x => x.SupplierId, x => x.Total, ct);

        var paymentSums = await db.SupplierTransactions.IgnoreQueryFilters().AsNoTracking()
            .Where(st => st.TenantId == tenantId && st.Type == SupplierTransactionType.Payment)
            .GroupBy(st => st.SupplierId)
            .Select(g => new { SupplierId = g.Key, TotalPayments = g.Sum(st => st.Amount) })
            .ToDictionaryAsync(x => x.SupplierId, x => x.TotalPayments, ct);

        var returnCreditSums = await db.SupplierReturns.IgnoreQueryFilters().AsNoTracking()
            .Where(sr => sr.TenantId == tenantId && sr.SettlementType != SettlementType.CashRefund)
            .GroupBy(sr => sr.SupplierId)
            .Select(g => new { SupplierId = g.Key, TotalReturns = g.Sum(sr => sr.TotalAmount) })
            .ToDictionaryAsync(x => x.SupplierId, x => x.TotalReturns, ct);

        var ledgerSums = await db.SupplierLedgerEntries.IgnoreQueryFilters().AsNoTracking()
            .Where(sle => sle.TenantId == tenantId)
            .GroupBy(sle => sle.SupplierId)
            .Select(g => new { SupplierId = g.Key, NetPayable = g.Sum(sle => sle.Credit - sle.Debit) })
            .ToDictionaryAsync(x => x.SupplierId, x => x.NetPayable, ct);

        var purchaseInvoicesBySupplier = purchaseInvoices
            .GroupBy(pi => pi.SupplierId)
            .ToDictionary(g => g.Key, g => g.ToList());
        var billTxnsBySupplier = billTxns
            .GroupBy(st => st.SupplierId)
            .ToDictionary(g => g.Key, g => g.ToList());

        foreach (var supplier in suppliers)
        {
            var totalBilled = 0m;
            var unmatchedInvoices = new Dictionary<(DateOnly Date, decimal Amount), int>();
            if (purchaseInvoicesBySupplier.TryGetValue(supplier.Id, out var invList))
            {
                foreach (var pi in invList)
                {
                    totalBilled += pi.TotalAmount;
                    var key = (pi.PurchaseDate, pi.TotalAmount);
                    unmatchedInvoices[key] = unmatchedInvoices.GetValueOrDefault(key) + 1;
                }
            }

            if (billTxnsBySupplier.TryGetValue(supplier.Id, out var txnList))
            {
                foreach (var bt in txnList)
                {
                    var key = (bt.TxnDate, bt.Amount);
                    if (unmatchedInvoices.TryGetValue(key, out var remaining) && remaining > 0)
                    {
                        unmatchedInvoices[key] = remaining - 1;
                    }
                    else
                    {
                        totalBilled += bt.Amount;
                    }
                }
            }

            var openingBalance = openingTxnSums.GetValueOrDefault(supplier.Id, 0m)
                + migrationOpeningSums.GetValueOrDefault(supplier.Id, 0m);
            var totalPaid = paymentSums.GetValueOrDefault(supplier.Id, 0m);
            var totalReturns = returnCreditSums.GetValueOrDefault(supplier.Id, 0m);
            var expectedPayable = totalBilled + openingBalance - totalPaid - totalReturns;

            var actualLedgerPayable = ledgerSums.GetValueOrDefault(supplier.Id, 0m);

            if (expectedPayable != actualLedgerPayable)
            {
                DriftCounter.Add(1,
                    new KeyValuePair<string, object?>("tenant_id", tenantId.ToString()),
                    new KeyValuePair<string, object?>("sweep", "supplier_payable_consistency"));

                await audit.WriteAsync(null, "reconciliation.drift_detected", "Supplier", supplier.Id.ToString(),
                    new
                    {
                        sweep = "supplier_payable_consistency",
                        supplierId = supplier.Id,
                        expected = expectedPayable,
                        actual = actualLedgerPayable
                    }, ct);
            }
        }
    }
}
