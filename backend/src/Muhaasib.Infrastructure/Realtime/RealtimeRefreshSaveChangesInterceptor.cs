using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Realtime;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.FinanceOps;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.OpeningBalances;
using Muhaasib.Domain.Purchasing;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Savings;
using Muhaasib.Domain.Suppliers;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Domain.Wasooli;

namespace Muhaasib.Infrastructure.Realtime;

/// <summary>
/// Captures domain entity mutations during SaveChanges and schedules display-trigger refresh
/// notifications on TransactionPostCommitContext so events are emitted strictly after DB commit
/// and never on failed saves, rollbacks, or idempotent replays.
/// </summary>
public sealed class RealtimeRefreshSaveChangesInterceptor : SaveChangesInterceptor
{
    private readonly IAccessScope _scope;
    private readonly IClientRequestContext _clientContext;
    private readonly IBusinessClock _clock;
    private readonly IRealtimeEventPublisher _publisher;
    private readonly TransactionPostCommitContext _postCommit;
    private readonly ILogger<RealtimeRefreshSaveChangesInterceptor> _logger;

    private List<PendingScopeEntry>? _staged;

    public RealtimeRefreshSaveChangesInterceptor(
        IAccessScope scope,
        IClientRequestContext clientContext,
        IBusinessClock clock,
        IRealtimeEventPublisher publisher,
        TransactionPostCommitContext postCommit,
        ILogger<RealtimeRefreshSaveChangesInterceptor> logger)
    {
        _scope = scope;
        _clientContext = clientContext;
        _clock = clock;
        _publisher = publisher;
        _postCommit = postCommit;
        _logger = logger;
    }

    public override InterceptionResult<int> SavingChanges(
        DbContextEventData eventData,
        InterceptionResult<int> result)
    {
        StageEntries(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        StageEntries(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        CommitStaged(eventData.Context);
        return base.SavedChanges(eventData, result);
    }

    public override ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData,
        int result,
        CancellationToken cancellationToken = default)
    {
        CommitStaged(eventData.Context);
        return base.SavedChangesAsync(eventData, result, cancellationToken);
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData)
    {
        _staged = null;
        base.SaveChangesFailed(eventData);
    }

    public override Task SaveChangesFailedAsync(
        DbContextErrorEventData eventData,
        CancellationToken cancellationToken = default)
    {
        _staged = null;
        return base.SaveChangesFailedAsync(eventData, cancellationToken);
    }

    private void StageEntries(DbContext? context)
    {
        _staged = null;
        if (context is null
            || context.Database.CurrentTransaction is null
            || !_scope.HasTenantContext
            || _scope.TenantId == Guid.Empty)
        {
            return;
        }

        var collected = new List<PendingScopeEntry>();
        var tenantId = _scope.TenantId;
        var entries = context.ChangeTracker.Entries().ToList();
        var parents = BuildParentBranchLookup(entries, tenantId);

        foreach (var entry in entries)
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            CollectScopes(entry.Entity, tenantId, parents, collected);
        }

        if (collected.Count == 0)
        {
            return;
        }

        if (_clientContext.IsOfflineSync)
        {
            var primaryBranchIds = collected.Select(c => c.BranchId).Distinct().ToList();
            foreach (var bid in primaryBranchIds)
            {
                collected.Add(new PendingScopeEntry(tenantId, bid, RealtimeEventScopes.Sync));
            }
        }

        _staged = collected;
    }

    private void CommitStaged(DbContext? context)
    {
        var batch = _staged;
        _staged = null;
        if (batch is null || batch.Count == 0 || context?.Database.CurrentTransaction is null)
        {
            return;
        }

        var sourceDeviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        var publisher = _publisher;
        var clock = _clock;
        var logger = _logger;

        // Group strictly by (TenantId, BranchId?) so each subscriber only sees scopes for allowed branches.
        var grouped = batch
            .GroupBy(x => (x.TenantId, x.BranchId))
            .Select(g => (
                g.Key.TenantId,
                g.Key.BranchId,
                Scopes: (IReadOnlyList<string>)g.Select(x => x.Scope).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray()))
            .ToArray();

        _postCommit.Enqueue(() =>
        {
            var occurredAt = clock.UtcNow;
            foreach (var group in grouped)
            {
                try
                {
                    publisher.Publish(group.TenantId, group.Scopes, group.BranchId, sourceDeviceId, occurredAt);
                }
                catch (Exception ex)
                {
                    // Push refresh notifications must never disrupt an already-committed business transaction.
                    logger.LogWarning(ex, "Failed to publish realtime refresh event for tenant {TenantId}.", group.TenantId);
                }
            }
        });
    }

    private static ParentBranchLookup BuildParentBranchLookup(
        List<Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry> entries,
        Guid tenantId)
    {
        Dictionary<Guid, Guid>? sales = null;
        Dictionary<Guid, Guid>? supplierReturns = null;
        Dictionary<Guid, Guid>? stockCounts = null;
        Dictionary<Guid, (Guid BranchId, Guid ReturnBranchId)>? exchanges = null;

        foreach (var entry in entries)
        {
            switch (entry.Entity)
            {
                case Sale sale when sale.TenantId == tenantId:
                    sales ??= new Dictionary<Guid, Guid>();
                    sales[sale.Id] = sale.BranchId;
                    break;
                case SupplierReturn sr when sr.TenantId == tenantId:
                    supplierReturns ??= new Dictionary<Guid, Guid>();
                    supplierReturns[sr.Id] = sr.BranchId;
                    break;
                case StockCountSession scs when scs.TenantId == tenantId:
                    stockCounts ??= new Dictionary<Guid, Guid>();
                    stockCounts[scs.Id] = scs.BranchId;
                    break;
                case SaleExchange se when se.TenantId == tenantId:
                    exchanges ??= new Dictionary<Guid, (Guid, Guid)>();
                    exchanges[se.Id] = (se.BranchId, se.ReturnBranchId);
                    break;
            }
        }

        return new ParentBranchLookup(sales, supplierReturns, stockCounts, exchanges);
    }

    private static void CollectScopes(
        object entity,
        Guid activeTenantId,
        ParentBranchLookup parents,
        List<PendingScopeEntry> target)
    {
        static void Add(List<PendingScopeEntry> list, Guid entityTenantId, Guid activeTenant, Guid? branchId, string scope)
        {
            if (entityTenantId == activeTenant)
            {
                list.Add(new PendingScopeEntry(activeTenant, branchId, scope));
            }
        }

        static Guid? ResolveParentBranch(Dictionary<Guid, Guid>? map, Guid id)
            => map is not null && map.TryGetValue(id, out var bid) ? bid : null;

        switch (entity)
        {
            // Inventory & Stock Movements
            case BranchInventory bi:
                Add(target, bi.TenantId, activeTenantId, bi.BranchId, RealtimeEventScopes.Inventory);
                break;
            case InventoryMovement im:
                Add(target, im.TenantId, activeTenantId, im.BranchId, RealtimeEventScopes.Inventory);
                break;
            case InventoryImei ii:
                Add(target, ii.TenantId, activeTenantId, ii.BranchId, RealtimeEventScopes.Inventory);
                break;
            case StockCountSession scs:
                Add(target, scs.TenantId, activeTenantId, scs.BranchId, RealtimeEventScopes.Inventory);
                break;
            case StockCountLine scl:
                Add(target, scl.TenantId, activeTenantId, ResolveParentBranch(parents.StockCounts, scl.SessionId), RealtimeEventScopes.Inventory);
                break;
            case PendingStockDiscrepancy psd:
                Add(target, psd.TenantId, activeTenantId, psd.BranchId, RealtimeEventScopes.Inventory);
                break;
            case InventoryCostPool icp:
                Add(target, icp.TenantId, activeTenantId, null, RealtimeEventScopes.Inventory);
                break;
            case InventoryCostHistory ich:
                Add(target, ich.TenantId, activeTenantId, ich.BranchId, RealtimeEventScopes.Inventory);
                break;
            case InventoryTransfer it:
                Add(target, it.TenantId, activeTenantId, it.FromBranchId, RealtimeEventScopes.Inventory);
                Add(target, it.TenantId, activeTenantId, it.ToBranchId, RealtimeEventScopes.Inventory);
                break;
            case InventoryTransferDiscrepancy itd:
                Add(target, itd.TenantId, activeTenantId, itd.FromBranchId, RealtimeEventScopes.Inventory);
                Add(target, itd.TenantId, activeTenantId, itd.ToBranchId, RealtimeEventScopes.Inventory);
                break;
            case InventoryTransferReceipt itr:
                Add(target, itr.TenantId, activeTenantId, itr.BranchId, RealtimeEventScopes.Inventory);
                break;

            // Catalog
            case Product p:
                Add(target, p.TenantId, activeTenantId, null, RealtimeEventScopes.Catalog);
                break;
            case ProductVariant pv:
                Add(target, pv.TenantId, activeTenantId, null, RealtimeEventScopes.Catalog);
                break;
            case ProductBarcode pb:
                Add(target, pb.TenantId, activeTenantId, null, RealtimeEventScopes.Catalog);
                break;
            case ProductCategory pc:
                Add(target, pc.TenantId, activeTenantId, null, RealtimeEventScopes.Catalog);
                break;
            case CategoryAttribute ca:
                Add(target, ca.TenantId, activeTenantId, null, RealtimeEventScopes.Catalog);
                break;

            // Sales
            case Sale s:
                Add(target, s.TenantId, activeTenantId, s.BranchId, RealtimeEventScopes.Sales);
                break;
            case SaleItem si:
                Add(target, si.TenantId, activeTenantId, ResolveParentBranch(parents.Sales, si.SaleId), RealtimeEventScopes.Sales);
                break;
            case SaleExchange se:
                Add(target, se.TenantId, activeTenantId, se.BranchId, RealtimeEventScopes.Sales);
                if (se.ReturnBranchId != se.BranchId)
                {
                    Add(target, se.TenantId, activeTenantId, se.ReturnBranchId, RealtimeEventScopes.Sales);
                }
                break;
            case SaleExchangeItem sei:
                if (parents.Exchanges is not null && parents.Exchanges.TryGetValue(sei.SaleExchangeId, out var exBranches))
                {
                    Add(target, sei.TenantId, activeTenantId, exBranches.BranchId, RealtimeEventScopes.Sales);
                    if (exBranches.ReturnBranchId != exBranches.BranchId)
                    {
                        Add(target, sei.TenantId, activeTenantId, exBranches.ReturnBranchId, RealtimeEventScopes.Sales);
                    }
                }
                else
                {
                    Add(target, sei.TenantId, activeTenantId, null, RealtimeEventScopes.Sales);
                }
                break;
            case CustomerPayment cp:
                Add(target, cp.TenantId, activeTenantId, ResolveParentBranch(parents.Sales, cp.SaleId), RealtimeEventScopes.Sales);
                break;
            case WarrantyRegistration wr:
                Add(target, wr.TenantId, activeTenantId, wr.BranchId, RealtimeEventScopes.Sales);
                break;

            // Customers & Consolidated Balances (tenant-wide per §7.2)
            case Customer c:
                Add(target, c.TenantId, activeTenantId, null, RealtimeEventScopes.Customers);
                break;
            case CustomerUdhaari cu:
                Add(target, cu.TenantId, activeTenantId, null, RealtimeEventScopes.Customers);
                if (cu.UdhaariType == CustomerUdhaariType.CashGiven)
                    Add(target, cu.TenantId, activeTenantId, cu.BranchId, RealtimeEventScopes.Cash);
                break;
            case CustomerUdhaariReversal cur:
                Add(target, cur.TenantId, activeTenantId, null, RealtimeEventScopes.Customers);
                if (cur.PaymentAccountId.HasValue)
                    Add(target, cur.TenantId, activeTenantId, cur.BranchId, RealtimeEventScopes.Cash);
                break;
            case CustomerLedgerEntry cle:
                Add(target, cle.TenantId, activeTenantId, null, RealtimeEventScopes.Customers);
                break;
            case CustomerAccountPayment cap:
                Add(target, cap.TenantId, activeTenantId, null, RealtimeEventScopes.Customers);
                break;
            case CustomerPaymentAllocation cpa:
                Add(target, cpa.TenantId, activeTenantId, null, RealtimeEventScopes.Customers);
                break;
            case CustomerPaymentAllocationReversal cpar:
                Add(target, cpar.TenantId, activeTenantId, null, RealtimeEventScopes.Customers);
                break;
            case PaymentReminder pr:
                Add(target, pr.TenantId, activeTenantId, null, RealtimeEventScopes.Customers);
                break;

            // Approvals
            case ApprovalRequest ar:
                Add(target, ar.TenantId, activeTenantId, ar.BranchId, RealtimeEventScopes.Approvals);
                break;
            case ApprovalThreshold at:
                Add(target, at.TenantId, activeTenantId, null, RealtimeEventScopes.Approvals);
                break;

            // Suppliers & Purchases
            case PurchaseInvoice pi:
                Add(target, pi.TenantId, activeTenantId, pi.BranchId, RealtimeEventScopes.Inventory);
                Add(target, pi.TenantId, activeTenantId, pi.BranchId, RealtimeEventScopes.Suppliers);
                break;
            case Purchase pu:
                Add(target, pu.TenantId, activeTenantId, pu.BranchId, RealtimeEventScopes.Inventory);
                Add(target, pu.TenantId, activeTenantId, pu.BranchId, RealtimeEventScopes.Suppliers);
                break;
            case Supplier sup:
                Add(target, sup.TenantId, activeTenantId, null, RealtimeEventScopes.Suppliers);
                break;
            case SupplierTransaction st:
                Add(target, st.TenantId, activeTenantId, st.BranchId, RealtimeEventScopes.Suppliers);
                break;
            case SupplierLedgerEntry sle:
                Add(target, sle.TenantId, activeTenantId, null, RealtimeEventScopes.Suppliers);
                break;
            case SupplierReturn sr:
                Add(target, sr.TenantId, activeTenantId, sr.BranchId, RealtimeEventScopes.Suppliers);
                break;
            case SupplierReturnItem sri:
                Add(target, sri.TenantId, activeTenantId, ResolveParentBranch(parents.SupplierReturns, sri.ReturnId), RealtimeEventScopes.Suppliers);
                break;

            // Savings
            case CustomerSavingsAccount csa:
                Add(target, csa.TenantId, activeTenantId, null, RealtimeEventScopes.Savings);
                break;
            case CustomerSavingsLedgerEntry csle:
                Add(target, csle.TenantId, activeTenantId, null, RealtimeEventScopes.Savings);
                break;
            case CustomerSavingsGift csg:
                Add(target, csg.TenantId, activeTenantId, csg.BranchId, RealtimeEventScopes.Savings);
                break;

            // Wasooli
            case WasooliAssignment wa:
                Add(target, wa.TenantId, activeTenantId, wa.BranchId, RealtimeEventScopes.Wasooli);
                break;
            case WasooliCollection wc:
                Add(target, wc.TenantId, activeTenantId, wc.BranchId, RealtimeEventScopes.Wasooli);
                break;
            case WasooliDeposit wd:
                Add(target, wd.TenantId, activeTenantId, wd.BranchId, RealtimeEventScopes.Wasooli);
                break;
            case WorkerCashLedgerEntry wcle:
                Add(target, wcle.TenantId, activeTenantId, wcle.BranchId, RealtimeEventScopes.Wasooli);
                break;

            // Expenses, Advances & Liabilities
            case ExpenseCategory ec:
                Add(target, ec.TenantId, activeTenantId, null, RealtimeEventScopes.Expenses);
                break;
            case Expense ex:
                Add(target, ex.TenantId, activeTenantId, ex.BranchId, RealtimeEventScopes.Expenses);
                break;
            case EmployeeAdvance ea:
                Add(target, ea.TenantId, activeTenantId, ea.BranchId, RealtimeEventScopes.Advances);
                break;
            case EmployeeAdvanceLedgerEntry eale:
                Add(target, eale.TenantId, activeTenantId, eale.BranchId, RealtimeEventScopes.Advances);
                break;
            case Liability l:
                Add(target, l.TenantId, activeTenantId, null, RealtimeEventScopes.Liabilities);
                break;
            case LiabilityPayment lp:
                Add(target, lp.TenantId, activeTenantId, null, RealtimeEventScopes.Liabilities);
                break;

            // Cash & Internal Transfers
            case FinancialAccount fa:
                Add(target, fa.TenantId, activeTenantId, fa.BranchId, RealtimeEventScopes.Cash);
                break;
            case InternalTransfer tr:
                Add(target, tr.TenantId, activeTenantId, tr.FromBranchId, RealtimeEventScopes.Cash);
                if (tr.ToBranchId != tr.FromBranchId)
                {
                    Add(target, tr.TenantId, activeTenantId, tr.ToBranchId, RealtimeEventScopes.Cash);
                }
                break;
            case FinancialAccountLedgerEntry fale:
                Add(target, fale.TenantId, activeTenantId, fale.BranchId, RealtimeEventScopes.Cash);
                break;
            case DailyCashSession dcs:
                Add(target, dcs.TenantId, activeTenantId, dcs.BranchId, RealtimeEventScopes.Cash);
                break;
            case DailyCashSessionEvent dcse:
                Add(target, dcse.TenantId, activeTenantId, dcse.BranchId, RealtimeEventScopes.Cash);
                break;

            // Opening Balances
            case OpeningBalanceMigrationSession obms:
                Add(target, obms.TenantId, activeTenantId, null, RealtimeEventScopes.OpeningBalances);
                break;
            case OpeningBalanceBatch obb:
                Add(target, obb.TenantId, activeTenantId, null, RealtimeEventScopes.OpeningBalances);
                break;
            case OpeningBalanceStagedLine obsl:
                Add(target, obsl.TenantId, activeTenantId, null, RealtimeEventScopes.OpeningBalances);
                break;
            case OpeningBalanceJournalEntry obje:
                Add(target, obje.TenantId, activeTenantId, obje.BranchId, RealtimeEventScopes.OpeningBalances);
                break;

            // Tenancy & Devices
            case Device d:
                Add(target, d.TenantId, activeTenantId, null, RealtimeEventScopes.Devices);
                break;
            case Branch b:
                Add(target, b.TenantId, activeTenantId, null, RealtimeEventScopes.Branches);
                break;
            case LocationTypeDefinition ltd:
                Add(target, ltd.TenantId, activeTenantId, null, RealtimeEventScopes.Branches);
                break;
            case Setting set:
                Add(target, set.TenantId, activeTenantId, set.BranchId, RealtimeEventScopes.Settings);
                break;
        }
    }

    private readonly record struct ParentBranchLookup(
        Dictionary<Guid, Guid>? Sales,
        Dictionary<Guid, Guid>? SupplierReturns,
        Dictionary<Guid, Guid>? StockCounts,
        Dictionary<Guid, (Guid BranchId, Guid ReturnBranchId)>? Exchanges);

    private readonly record struct PendingScopeEntry(Guid TenantId, Guid? BranchId, string Scope);
}
