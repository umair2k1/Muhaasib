using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Platform;
using Muhaasib.Domain.Security;
using Muhaasib.Domain.Suppliers;
using Muhaasib.Domain.Purchasing;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Customers;

namespace Muhaasib.Infrastructure.Persistence;

public static class QueryFilters
{
    private sealed class ScopeReplacer : ExpressionVisitor
    {
        private readonly ParameterExpression _scopeParam;
        private readonly Expression _scopeAccess;

        public ScopeReplacer(ParameterExpression scopeParam, Expression scopeAccess)
        {
            _scopeParam = scopeParam;
            _scopeAccess = scopeAccess;
        }

        protected override Expression VisitParameter(ParameterExpression node)
        {
            if (node == _scopeParam)
            {
                return _scopeAccess;
            }
            return base.VisitParameter(node);
        }
    }

    public static void ApplyAll(ModelBuilder modelBuilder, Expression<Func<IAccessScope>> scopeAccessor)
    {
        var scopeAccess = scopeAccessor.Body;

        ApplyFilter<Tenant>(modelBuilder, scopeAccess, (t, s) => s.TenantId == Guid.Empty || t.Id == s.TenantId);
        ApplyFilter<Branch>(modelBuilder, scopeAccess, (b, s) => b.TenantId == s.TenantId);
        ApplyFilter<LocationTypeDefinition>(modelBuilder, scopeAccess, (lt, s) => lt.TenantId == s.TenantId);
        ApplyFilter<Setting>(modelBuilder, scopeAccess, (s, scope) => s.TenantId == scope.TenantId);
        ApplyFilter<ApprovalRequest>(modelBuilder, scopeAccess, (ar, s) => ar.TenantId == s.TenantId && (ar.BranchId == null || s.AllBranches || s.BranchIds.Contains(ar.BranchId.Value)));
        ApplyFilter<ApprovalThreshold>(modelBuilder, scopeAccess, (at, s) => at.TenantId == s.TenantId);
        ApplyFilter<Device>(modelBuilder, scopeAccess, (d, s) => d.TenantId == s.TenantId);
        ApplyFilter<TenantEncryptionKey>(modelBuilder, scopeAccess, (k, s) => k.TenantId == s.TenantId);
        ApplyFilter<Muhaasib.Domain.Documents.DocumentAttachment>(modelBuilder, scopeAccess, (d, s) => d.TenantId == s.TenantId && (d.BranchId == null || s.AllBranches || s.BranchIds.Contains(d.BranchId.Value)));
        ApplyFilter<AuditLogEntry>(modelBuilder, scopeAccess, (a, s) => a.TenantId == s.TenantId && (a.BranchId == null || s.AllBranches || s.BranchIds.Contains(a.BranchId.Value)));
        ApplyFilter<BackupRecord>(modelBuilder, scopeAccess, (br, s) => br.TenantId == s.TenantId);
        ApplyFilter<BackupAlert>(modelBuilder, scopeAccess, (ba, s) => ba.TenantId == s.TenantId);
        ApplyFilter<BackupDeliveryReceipt>(modelBuilder, scopeAccess, (bd, s) => bd.TenantId == s.TenantId);
        ApplyFilter<ClientDiagnosticReport>(modelBuilder, scopeAccess, (r, s) => r.TenantId == s.TenantId && (r.BranchId == null || s.AllBranches || s.BranchIds.Contains(r.BranchId.Value)));
        ApplyFilter<DiagnosticLogEntry>(modelBuilder, scopeAccess, (d, s) => d.TenantId == s.TenantId);
        ApplyFilter<IdempotencyRecord>(modelBuilder, scopeAccess, (i, s) => i.TenantId == s.TenantId);
        ApplyFilter<ProductCategory>(modelBuilder, scopeAccess, (pc, s) => pc.TenantId == s.TenantId);
        ApplyFilter<CategoryAttribute>(modelBuilder, scopeAccess, (ca, s) => ca.TenantId == s.TenantId);
        ApplyFilter<Product>(modelBuilder, scopeAccess, (p, s) => p.TenantId == s.TenantId);
        ApplyFilter<ProductVariant>(modelBuilder, scopeAccess, (pv, s) => pv.TenantId == s.TenantId);
        ApplyFilter<ProductBarcode>(modelBuilder, scopeAccess, (pb, s) => pb.TenantId == s.TenantId);
        ApplyFilter<ExternalBarcodeCache>(modelBuilder, scopeAccess, (ebc, s) => ebc.TenantId == s.TenantId);
        ApplyFilter<BranchInventory>(modelBuilder, scopeAccess, (bi, s) => bi.TenantId == s.TenantId && (s.AllBranches || s.BranchIds.Contains(bi.BranchId)));
        ApplyFilter<InventoryCostPool>(modelBuilder, scopeAccess, (icp, s) => icp.TenantId == s.TenantId);
        ApplyFilter<InventoryCostHistory>(modelBuilder, scopeAccess, (ich, s) => ich.TenantId == s.TenantId && (s.AllBranches || s.BranchIds.Contains(ich.BranchId)));
        ApplyFilter<InventoryMovement>(modelBuilder, scopeAccess, (im, s) => im.TenantId == s.TenantId && (s.AllBranches || s.BranchIds.Contains(im.BranchId)));
        ApplyFilter<InventoryImei>(modelBuilder, scopeAccess, (ii, s) => ii.TenantId == s.TenantId && (s.AllBranches || s.BranchIds.Contains(ii.BranchId) || ii.Status == "InTransit"));
        ApplyFilter<PurchaseInvoice>(modelBuilder, scopeAccess, (pi, s) => pi.TenantId == s.TenantId && (s.AllBranches || s.BranchIds.Contains(pi.BranchId)));
        ApplyFilter<PurchaseExtractionDraft>(modelBuilder, scopeAccess, (d, s) => d.TenantId == s.TenantId && (s.AllBranches || s.BranchIds.Contains(d.BranchId)));
        ApplyFilter<Purchase>(modelBuilder, scopeAccess, (p, s) => p.TenantId == s.TenantId && (s.AllBranches || s.BranchIds.Contains(p.BranchId)));
        ApplyFilter<Supplier>(modelBuilder, scopeAccess, (su, s) => su.TenantId == s.TenantId);
        ApplyFilter<ImportBatch>(modelBuilder, scopeAccess, (ib, s) => ib.TenantId == s.TenantId && (ib.BranchId == null || s.AllBranches || s.BranchIds.Contains(ib.BranchId.Value)));
        ApplyFilter<InventoryTransfer>(modelBuilder, scopeAccess, (it, s) => it.TenantId == s.TenantId && (s.AllBranches || s.BranchIds.Contains(it.FromBranchId) || s.BranchIds.Contains(it.ToBranchId)));
        ApplyFilter<InventoryTransferReceipt>(modelBuilder, scopeAccess, (itr, s) => itr.TenantId == s.TenantId && (s.AllBranches || s.BranchIds.Contains(itr.BranchId)));
        ApplyFilter<InventoryTransferDiscrepancy>(modelBuilder, scopeAccess, (itd, s) => itd.TenantId == s.TenantId && (s.AllBranches || s.BranchIds.Contains(itd.FromBranchId) || s.BranchIds.Contains(itd.ToBranchId)));
        ApplyFilter<StockCountSession>(modelBuilder, scopeAccess, (sc, s) => sc.TenantId == s.TenantId && (s.AllBranches || s.BranchIds.Contains(sc.BranchId)));
        ApplyFilter<PendingStockDiscrepancy>(modelBuilder, scopeAccess, (psd, s) => psd.TenantId == s.TenantId && (s.AllBranches || s.BranchIds.Contains(psd.BranchId)));
        ApplyFilter<StockCountLine>(modelBuilder, scopeAccess, (scl, s) => scl.TenantId == s.TenantId);
        ApplyFilter<Sale>(modelBuilder, scopeAccess, (sale, s) => sale.TenantId == s.TenantId && (s.AllBranches || s.BranchIds.Contains(sale.BranchId)));
        ApplyFilter<SaleItem>(modelBuilder, scopeAccess, (item, s) => item.TenantId == s.TenantId);
        ApplyFilter<SaleExchange>(modelBuilder, scopeAccess, (ex, s) => ex.TenantId == s.TenantId && (s.AllBranches || s.BranchIds.Contains(ex.BranchId)));
        ApplyFilter<SaleExchangeItem>(modelBuilder, scopeAccess, (exi, s) => exi.TenantId == s.TenantId);
        ApplyFilter<CreditNote>(modelBuilder, scopeAccess, (cn, s) => cn.TenantId == s.TenantId && (s.AllBranches || s.BranchIds.Contains(cn.BranchId)));
        ApplyFilter<CreditNoteItem>(modelBuilder, scopeAccess, (cni, s) => cni.TenantId == s.TenantId);
        ApplyFilter<DeliveryChallan>(modelBuilder, scopeAccess, (dc, s) => dc.TenantId == s.TenantId && (s.AllBranches || s.BranchIds.Contains(dc.BranchId)));
        ApplyFilter<DeliveryChallanItem>(modelBuilder, scopeAccess, (dci, s) => dci.TenantId == s.TenantId);
        ApplyFilter<PaymentReceipt>(modelBuilder, scopeAccess, (pr, s) => pr.TenantId == s.TenantId && (s.AllBranches || s.BranchIds.Contains(pr.BranchId)));
        ApplyFilter<WarrantyRegistration>(modelBuilder, scopeAccess, (wr, s) => wr.TenantId == s.TenantId && (s.AllBranches || s.BranchIds.Contains(wr.BranchId)));
        ApplyFilter<Customer>(modelBuilder, scopeAccess, (c, s) => c.TenantId == s.TenantId);
        ApplyFilter<CustomerUdhaari>(modelBuilder, scopeAccess, (u, s) => u.TenantId == s.TenantId && (s.AllBranches || s.BranchIds.Contains(u.BranchId)));
        ApplyFilter<CustomerUdhaariReversal>(modelBuilder, scopeAccess, (r, s) => r.TenantId == s.TenantId && (s.AllBranches || s.BranchIds.Contains(r.BranchId)));
        ApplyFilter<CustomerLedgerEntry>(modelBuilder, scopeAccess, (cle, s) => cle.TenantId == s.TenantId && (cle.BranchId == null || s.AllBranches || s.BranchIds.Contains(cle.BranchId.Value)));
        ApplyFilter<CustomerAccountPayment>(modelBuilder, scopeAccess, (cap, s) => cap.TenantId == s.TenantId);
        ApplyFilter<CustomerPaymentAllocation>(modelBuilder, scopeAccess, (cpa, s) => cpa.TenantId == s.TenantId);
        ApplyFilter<CustomerPaymentAllocationReversal>(modelBuilder, scopeAccess, (r, s) => r.TenantId == s.TenantId);
        ApplyFilter<PaymentReminder>(modelBuilder, scopeAccess, (pr, s) => pr.TenantId == s.TenantId);
        ApplyFilter<CustomerPayment>(modelBuilder, scopeAccess, (cp, s) => cp.TenantId == s.TenantId);
        ApplyFilter<InvoiceNumberRange>(modelBuilder, scopeAccess, (r, s) => r.TenantId == s.TenantId && (s.AllBranches || s.BranchIds.Contains(r.BranchId)));
        ApplyFilter<PaymentVerification>(modelBuilder, scopeAccess, (pv, s) => pv.TenantId == s.TenantId && (s.AllBranches || s.BranchIds.Contains(pv.BranchId)));
        ApplyFilter<SupplierTransaction>(modelBuilder, scopeAccess, (st, s) => st.TenantId == s.TenantId && (st.BranchId == null || s.AllBranches || s.BranchIds.Contains(st.BranchId.Value)));
        ApplyFilter<SupplierLedgerEntry>(modelBuilder, scopeAccess, (sle, s) => sle.TenantId == s.TenantId && (sle.BranchId == null || s.AllBranches || s.BranchIds.Contains(sle.BranchId.Value)));
        ApplyFilter<SupplierReturn>(modelBuilder, scopeAccess, (sr, s) => sr.TenantId == s.TenantId && (s.AllBranches || s.BranchIds.Contains(sr.BranchId)));
        ApplyFilter<SupplierReturnItem>(modelBuilder, scopeAccess, (sri, s) => sri.TenantId == s.TenantId);
        ApplyFilter<DebitNote>(modelBuilder, scopeAccess, (dn, s) => dn.TenantId == s.TenantId && (s.AllBranches || s.BranchIds.Contains(dn.BranchId)));
        ApplyFilter<DebitNoteItem>(modelBuilder, scopeAccess, (dni, s) => dni.TenantId == s.TenantId);
        ApplyFilter<Muhaasib.Domain.FinanceOps.ExpenseCategory>(modelBuilder, scopeAccess, (ec, s) => ec.TenantId == s.TenantId);
        ApplyFilter<Muhaasib.Domain.FinanceOps.Expense>(modelBuilder, scopeAccess, (e, s) => e.TenantId == s.TenantId && (e.BranchId == null || s.AllBranches || s.BranchIds.Contains(e.BranchId.Value)));
        ApplyFilter<Muhaasib.Domain.FinanceOps.EmployeeAdvance>(modelBuilder, scopeAccess, (ea, s) => ea.TenantId == s.TenantId);
        ApplyFilter<Muhaasib.Domain.FinanceOps.EmployeeAdvanceLedgerEntry>(modelBuilder, scopeAccess, (eal, s) => eal.TenantId == s.TenantId);
        ApplyFilter<Muhaasib.Domain.FinanceOps.Liability>(modelBuilder, scopeAccess, (l, s) => l.TenantId == s.TenantId);
        ApplyFilter<Muhaasib.Domain.FinanceOps.LiabilityPayment>(modelBuilder, scopeAccess, (lp, s) => lp.TenantId == s.TenantId);
        ApplyFilter<Muhaasib.Domain.Wasooli.WasooliAssignment>(modelBuilder, scopeAccess, (wa, s) => wa.TenantId == s.TenantId);
        ApplyFilter<Muhaasib.Domain.Wasooli.WasooliCollection>(modelBuilder, scopeAccess, (wc, s) => wc.TenantId == s.TenantId);
        ApplyFilter<Muhaasib.Domain.Wasooli.WasooliDeposit>(modelBuilder, scopeAccess, (wd, s) => wd.TenantId == s.TenantId);
        ApplyFilter<Muhaasib.Domain.Wasooli.WorkerCashLedgerEntry>(modelBuilder, scopeAccess, (wl, s) => wl.TenantId == s.TenantId);
        ApplyFilter<Muhaasib.Domain.Savings.CustomerSavingsAccount>(modelBuilder, scopeAccess, (sa, s) => sa.TenantId == s.TenantId);
        ApplyFilter<Muhaasib.Domain.Savings.CustomerSavingsLedgerEntry>(modelBuilder, scopeAccess, (sl, s) => sl.TenantId == s.TenantId);
        ApplyFilter<Muhaasib.Domain.Savings.CustomerSavingsGift>(modelBuilder, scopeAccess, (sg, s) => sg.TenantId == s.TenantId);
        ApplyFilter<Muhaasib.Domain.Cash.FinancialAccount>(modelBuilder, scopeAccess, (fa, s) => fa.TenantId == s.TenantId);
        ApplyFilter<Muhaasib.Domain.Cash.InternalTransfer>(modelBuilder, scopeAccess, (it, s) => it.TenantId == s.TenantId);
        ApplyFilter<Muhaasib.Domain.Cash.FinancialAccountLedgerEntry>(modelBuilder, scopeAccess, (fl, s) => fl.TenantId == s.TenantId);
        ApplyFilter<Muhaasib.Domain.Cash.DailyCashSession>(modelBuilder, scopeAccess, (ds, s) => ds.TenantId == s.TenantId);
        ApplyFilter<Muhaasib.Domain.Cash.DailyCashSessionEvent>(modelBuilder, scopeAccess, (de, s) => de.TenantId == s.TenantId);
        ApplyFilter<Muhaasib.Domain.OpeningBalances.OpeningBalanceMigrationSession>(modelBuilder, scopeAccess, (obs, s) => obs.TenantId == s.TenantId);
        ApplyFilter<Muhaasib.Domain.OpeningBalances.OpeningBalanceBatch>(modelBuilder, scopeAccess, (obb, s) => obb.TenantId == s.TenantId);
        ApplyFilter<Muhaasib.Domain.OpeningBalances.OpeningBalanceStagedLine>(modelBuilder, scopeAccess, (obl, s) => obl.TenantId == s.TenantId);
        ApplyFilter<Muhaasib.Domain.OpeningBalances.OpeningBalanceJournalEntry>(modelBuilder, scopeAccess, (obj, s) => obj.TenantId == s.TenantId);
    }
    private static void ApplyFilter<TEntity>(
        ModelBuilder modelBuilder,
        Expression scopeAccess,
        Expression<Func<TEntity, IAccessScope, bool>> template)
        where TEntity : class
    {
        var entityParam = template.Parameters[0];
        var scopeParam = template.Parameters[1];

        var replacer = new ScopeReplacer(scopeParam, scopeAccess);
        var newBody = replacer.Visit(template.Body);

        var lambda = Expression.Lambda<Func<TEntity, bool>>(newBody, entityParam);
        modelBuilder.Entity<TEntity>().HasQueryFilter(lambda);
    }

    public static void ApplyAll(ModelBuilder modelBuilder, IAccessScope scope)
    {
        ApplyAll(modelBuilder, () => scope);
    }
}
