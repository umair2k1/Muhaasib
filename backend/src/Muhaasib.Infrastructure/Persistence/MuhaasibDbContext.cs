using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Platform;
using Muhaasib.Domain.Security;
using Muhaasib.Domain.Suppliers;
using Muhaasib.Domain.Purchasing;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Catalog;
namespace Muhaasib.Infrastructure.Persistence;

public class MuhaasibDbContext : DbContext, Muhaasib.Application.Abstractions.IAppDbContext
{
    private readonly IAccessScope _scope;

    public MuhaasibDbContext(DbContextOptions<MuhaasibDbContext> options, IAccessScope scope) : base(options)
    {
        _scope = scope;
    }

    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<LocationTypeDefinition> LocationTypes => Set<LocationTypeDefinition>();
    public DbSet<Setting> Settings => Set<Setting>();
    public DbSet<ApprovalRequest> ApprovalRequests => Set<ApprovalRequest>();
    public DbSet<ApprovalThreshold> ApprovalThresholds => Set<ApprovalThreshold>();
    public DbSet<Device> Devices => Set<Device>();
    public DbSet<TenantEncryptionKey> TenantEncryptionKeys => Set<TenantEncryptionKey>();
    public DbSet<Muhaasib.Domain.Documents.DocumentAttachment> DocumentAttachments => Set<Muhaasib.Domain.Documents.DocumentAttachment>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<UserBranch> UserBranches => Set<UserBranch>();
    public DbSet<UserRoleAssignment> UserRoleAssignments => Set<UserRoleAssignment>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<AuditLogEntry> AuditLogEntries => Set<AuditLogEntry>();
    public DbSet<BackupRecord> BackupRecords => Set<BackupRecord>();
    public DbSet<BackupAlert> BackupAlerts => Set<BackupAlert>();
    public DbSet<BackupDeliveryReceipt> BackupDeliveryReceipts => Set<BackupDeliveryReceipt>();
    public DbSet<ClientDiagnosticReport> ClientDiagnosticReports => Set<ClientDiagnosticReport>();
    public DbSet<DiagnosticLogEntry> DiagnosticLogEntries => Set<DiagnosticLogEntry>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();
    public DbSet<ProductCategory> ProductCategories => Set<ProductCategory>();
    public DbSet<CategoryAttribute> CategoryAttributes => Set<CategoryAttribute>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductVariant> ProductVariants => Set<ProductVariant>();
    public DbSet<ProductBarcode> ProductBarcodes => Set<ProductBarcode>();
    public DbSet<ExternalBarcodeCache> ExternalBarcodeCaches => Set<ExternalBarcodeCache>();
    public DbSet<BranchInventory> BranchInventories => Set<BranchInventory>();
    public DbSet<InventoryCostPool> InventoryCostPools => Set<InventoryCostPool>();
    public DbSet<InventoryCostHistory> InventoryCostHistories => Set<InventoryCostHistory>();
    public DbSet<InventoryImei> InventoryImeis => Set<InventoryImei>();
    public DbSet<InventoryMovement> InventoryMovements => Set<InventoryMovement>();
    public DbSet<PurchaseInvoice> PurchaseInvoices => Set<PurchaseInvoice>();
    public DbSet<PurchaseExtractionDraft> PurchaseExtractionDrafts => Set<PurchaseExtractionDraft>();
    public DbSet<Purchase> Purchases => Set<Purchase>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<ImportBatch> ImportBatches => Set<ImportBatch>();
    public DbSet<InventoryTransfer> InventoryTransfers => Set<InventoryTransfer>();
    public DbSet<InventoryTransferReceipt> InventoryTransferReceipts => Set<InventoryTransferReceipt>();
    public DbSet<InventoryTransferDiscrepancy> InventoryTransferDiscrepancies => Set<InventoryTransferDiscrepancy>();
    public DbSet<StockCountSession> StockCountSessions => Set<StockCountSession>();
    public DbSet<StockCountLine> StockCountLines => Set<StockCountLine>();
    public DbSet<PendingStockDiscrepancy> PendingStockDiscrepancies => Set<PendingStockDiscrepancy>();
    public DbSet<Muhaasib.Domain.Sales.InvoiceSequence> InvoiceSequences => Set<Muhaasib.Domain.Sales.InvoiceSequence>();
    public DbSet<Muhaasib.Domain.Sales.InvoiceNumberRange> InvoiceNumberRanges => Set<Muhaasib.Domain.Sales.InvoiceNumberRange>();
    public DbSet<Muhaasib.Domain.Sales.PaymentVerification> PaymentVerifications => Set<Muhaasib.Domain.Sales.PaymentVerification>();
    public DbSet<Muhaasib.Domain.Sales.Sale> Sales => Set<Muhaasib.Domain.Sales.Sale>();
    public DbSet<Muhaasib.Domain.Sales.SaleItem> SaleItems => Set<Muhaasib.Domain.Sales.SaleItem>();
    public DbSet<Muhaasib.Domain.Sales.SaleExchange> SaleExchanges => Set<Muhaasib.Domain.Sales.SaleExchange>();
    public DbSet<Muhaasib.Domain.Sales.SaleExchangeItem> SaleExchangeItems => Set<Muhaasib.Domain.Sales.SaleExchangeItem>();
    public DbSet<Muhaasib.Domain.Sales.CreditNote> CreditNotes => Set<Muhaasib.Domain.Sales.CreditNote>();
    public DbSet<Muhaasib.Domain.Sales.CreditNoteItem> CreditNoteItems => Set<Muhaasib.Domain.Sales.CreditNoteItem>();
    public DbSet<Muhaasib.Domain.Sales.DeliveryChallan> DeliveryChallans => Set<Muhaasib.Domain.Sales.DeliveryChallan>();
    public DbSet<Muhaasib.Domain.Sales.DeliveryChallanItem> DeliveryChallanItems => Set<Muhaasib.Domain.Sales.DeliveryChallanItem>();
    public DbSet<Muhaasib.Domain.Sales.PaymentReceipt> PaymentReceipts => Set<Muhaasib.Domain.Sales.PaymentReceipt>();
    public DbSet<Muhaasib.Domain.Sales.WarrantyRegistration> WarrantyRegistrations => Set<Muhaasib.Domain.Sales.WarrantyRegistration>();
    public DbSet<Muhaasib.Domain.Customers.Customer> Customers => Set<Muhaasib.Domain.Customers.Customer>();
    public DbSet<Muhaasib.Domain.Customers.CustomerUdhaari> CustomerUdhaari => Set<Muhaasib.Domain.Customers.CustomerUdhaari>();
    public DbSet<Muhaasib.Domain.Customers.CustomerUdhaariReversal> CustomerUdhaariReversals => Set<Muhaasib.Domain.Customers.CustomerUdhaariReversal>();
    public DbSet<Muhaasib.Domain.Customers.CustomerLedgerEntry> CustomerLedgerEntries => Set<Muhaasib.Domain.Customers.CustomerLedgerEntry>();
    public DbSet<Muhaasib.Domain.Customers.CustomerAccountPayment> CustomerAccountPayments => Set<Muhaasib.Domain.Customers.CustomerAccountPayment>();
    public DbSet<Muhaasib.Domain.Customers.CustomerPaymentAllocation> CustomerPaymentAllocations => Set<Muhaasib.Domain.Customers.CustomerPaymentAllocation>();
    public DbSet<Muhaasib.Domain.Customers.CustomerPaymentAllocationReversal> CustomerPaymentAllocationReversals => Set<Muhaasib.Domain.Customers.CustomerPaymentAllocationReversal>();
    public DbSet<Muhaasib.Domain.Customers.PaymentReminder> PaymentReminders => Set<Muhaasib.Domain.Customers.PaymentReminder>();
    public DbSet<Muhaasib.Domain.Sales.CustomerPayment> CustomerPayments => Set<Muhaasib.Domain.Sales.CustomerPayment>();
    public DbSet<Muhaasib.Domain.Suppliers.SupplierTransaction> SupplierTransactions => Set<Muhaasib.Domain.Suppliers.SupplierTransaction>();
    public DbSet<Muhaasib.Domain.Suppliers.SupplierLedgerEntry> SupplierLedgerEntries => Set<Muhaasib.Domain.Suppliers.SupplierLedgerEntry>();
    public DbSet<Muhaasib.Domain.Suppliers.SupplierReturn> SupplierReturns => Set<Muhaasib.Domain.Suppliers.SupplierReturn>();
    public DbSet<Muhaasib.Domain.Suppliers.SupplierReturnItem> SupplierReturnItems => Set<Muhaasib.Domain.Suppliers.SupplierReturnItem>();
    public DbSet<Muhaasib.Domain.Suppliers.DebitNote> DebitNotes => Set<Muhaasib.Domain.Suppliers.DebitNote>();
    public DbSet<Muhaasib.Domain.Suppliers.DebitNoteItem> DebitNoteItems => Set<Muhaasib.Domain.Suppliers.DebitNoteItem>();
    public DbSet<Muhaasib.Domain.FinanceOps.ExpenseCategory> ExpenseCategories => Set<Muhaasib.Domain.FinanceOps.ExpenseCategory>();
    public DbSet<Muhaasib.Domain.FinanceOps.Expense> Expenses => Set<Muhaasib.Domain.FinanceOps.Expense>();
    public DbSet<Muhaasib.Domain.FinanceOps.EmployeeAdvance> EmployeeAdvances => Set<Muhaasib.Domain.FinanceOps.EmployeeAdvance>();
    public DbSet<Muhaasib.Domain.FinanceOps.EmployeeAdvanceLedgerEntry> EmployeeAdvanceLedgerEntries => Set<Muhaasib.Domain.FinanceOps.EmployeeAdvanceLedgerEntry>();
    public DbSet<Muhaasib.Domain.FinanceOps.Liability> Liabilities => Set<Muhaasib.Domain.FinanceOps.Liability>();
    public DbSet<Muhaasib.Domain.FinanceOps.LiabilityPayment> LiabilityPayments => Set<Muhaasib.Domain.FinanceOps.LiabilityPayment>();
    public DbSet<Muhaasib.Domain.Wasooli.WasooliAssignment> WasooliAssignments => Set<Muhaasib.Domain.Wasooli.WasooliAssignment>();
    public DbSet<Muhaasib.Domain.Wasooli.WasooliCollection> WasooliCollections => Set<Muhaasib.Domain.Wasooli.WasooliCollection>();
    public DbSet<Muhaasib.Domain.Wasooli.WasooliDeposit> WasooliDeposits => Set<Muhaasib.Domain.Wasooli.WasooliDeposit>();
    public DbSet<Muhaasib.Domain.Wasooli.WorkerCashLedgerEntry> WorkerCashLedgerEntries => Set<Muhaasib.Domain.Wasooli.WorkerCashLedgerEntry>();
    public DbSet<Muhaasib.Domain.Savings.CustomerSavingsAccount> CustomerSavingsAccounts => Set<Muhaasib.Domain.Savings.CustomerSavingsAccount>();
    public DbSet<Muhaasib.Domain.Savings.CustomerSavingsLedgerEntry> CustomerSavingsLedgerEntries => Set<Muhaasib.Domain.Savings.CustomerSavingsLedgerEntry>();
    public DbSet<Muhaasib.Domain.Savings.CustomerSavingsGift> CustomerSavingsGifts => Set<Muhaasib.Domain.Savings.CustomerSavingsGift>();
    public DbSet<Muhaasib.Domain.Cash.FinancialAccount> FinancialAccounts => Set<Muhaasib.Domain.Cash.FinancialAccount>();
    public DbSet<Muhaasib.Domain.Cash.InternalTransfer> InternalTransfers => Set<Muhaasib.Domain.Cash.InternalTransfer>();
    public DbSet<Muhaasib.Domain.Cash.FinancialAccountLedgerEntry> FinancialAccountLedgerEntries => Set<Muhaasib.Domain.Cash.FinancialAccountLedgerEntry>();
    public DbSet<Muhaasib.Domain.Cash.DailyCashSession> DailyCashSessions => Set<Muhaasib.Domain.Cash.DailyCashSession>();
    public DbSet<Muhaasib.Domain.Cash.DailyCashSessionEvent> DailyCashSessionEvents => Set<Muhaasib.Domain.Cash.DailyCashSessionEvent>();
    public DbSet<Muhaasib.Domain.OpeningBalances.OpeningBalanceMigrationSession> OpeningBalanceMigrationSessions => Set<Muhaasib.Domain.OpeningBalances.OpeningBalanceMigrationSession>();
    public DbSet<Muhaasib.Domain.OpeningBalances.OpeningBalanceBatch> OpeningBalanceBatches => Set<Muhaasib.Domain.OpeningBalances.OpeningBalanceBatch>();
    public DbSet<Muhaasib.Domain.OpeningBalances.OpeningBalanceStagedLine> OpeningBalanceStagedLines => Set<Muhaasib.Domain.OpeningBalances.OpeningBalanceStagedLine>();
    public DbSet<Muhaasib.Domain.OpeningBalances.OpeningBalanceJournalEntry> OpeningBalanceJournalEntries => Set<Muhaasib.Domain.OpeningBalances.OpeningBalanceJournalEntry>();
    public Task<int> ExecuteRawSqlAsync(string sql, object[] parameters, CancellationToken ct = default)
        => Database.ExecuteSqlRawAsync(sql, parameters, ct);

    public Task<bool> IsOfflineDuplicateApprovalConsumedAsync(Guid tenantId, Guid approvalRequestId, CancellationToken ct = default)
    {
        var approvalIdText = approvalRequestId.ToString();
        return AuditLogEntries
            .FromSqlInterpolated($@"
                SELECT * FROM public.audit_log
                WHERE tenant_id = {tenantId}
                  AND action = 'sale.checkout'
                  AND changes->>'offlineDuplicateOverrideApprovalId' = {approvalIdText}
                LIMIT 1")
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(ct);
    }

    public IQueryable<Product> FilterProductsByAttribute(IQueryable<Product> query, string key, string? value)
    {
        var normalizedKey = key.Trim().ToLowerInvariant();
        if (!string.IsNullOrWhiteSpace(value))
        {
            var filterJson = System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, string>
            {
                [normalizedKey] = value.Trim()
            });
            return query.Where(p =>
                EF.Functions.JsonContains(p.AttributeValues, filterJson)
                || p.Variants.Any(v => v.IsActive && EF.Functions.JsonContains(v.AttributeValues, filterJson)));
        }

        return query.Where(p =>
            EF.Functions.JsonExists(p.AttributeValues, normalizedKey)
            || p.Variants.Any(v => v.IsActive && EF.Functions.JsonExists(v.AttributeValues, normalizedKey)));
    }

    public IQueryable<Muhaasib.Domain.Customers.Customer> FilterCustomersByLabel(
        IQueryable<Muhaasib.Domain.Customers.Customer> query,
        Guid tenantId,
        string label)
    {
        var normalizedLabel = label.Trim().ToLowerInvariant();
        if (normalizedLabel.Length == 0)
        {
            return query;
        }

        var matchingIds = Customers
            .FromSqlInterpolated($@"
                SELECT * FROM public.customers
                WHERE tenant_id = {tenantId}
                  AND EXISTS (
                      SELECT 1 FROM jsonb_array_elements_text(labels) AS lbl
                      WHERE lower(lbl) = {normalizedLabel}
                  )")
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Select(c => c.Id);

        return query.Where(c => matchingIds.Contains(c.Id));
    }

    public IQueryable<Muhaasib.Domain.Customers.Customer> SearchCustomers(
        IQueryable<Muhaasib.Domain.Customers.Customer> query,
        Guid tenantId,
        string term)
    {
        var normalizedTerm = term.Trim().ToLowerInvariant();
        if (normalizedTerm.Length == 0)
        {
            return query;
        }

        // Uses strpos(lower(...)) rather than LIKE so '%', '_', and '\' match literally.
        var matchingIds = Customers
            .FromSqlInterpolated($@"
                SELECT * FROM public.customers
                WHERE tenant_id = {tenantId}
                  AND (
                      strpos(lower(name), {normalizedTerm}) > 0
                      OR (phone IS NOT NULL AND strpos(lower(phone), {normalizedTerm}) > 0)
                      OR (address IS NOT NULL AND strpos(lower(address), {normalizedTerm}) > 0)
                      OR EXISTS (
                          SELECT 1 FROM jsonb_array_elements_text(labels) AS lbl
                          WHERE strpos(lower(lbl), {normalizedTerm}) > 0
                      )
                  )")
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Select(c => c.Id);

        return query.Where(c => matchingIds.Contains(c.Id));
    }

    public IQueryable<Muhaasib.Domain.Customers.CustomerAccountPayment> GetRecentCustomerAccountPayments(
        Guid tenantId,
        Guid[] customerIds,
        int limitPerCustomer)
    {
        if (customerIds.Length == 0 || limitPerCustomer <= 0)
        {
            return CustomerAccountPayments.AsNoTracking().Where(_ => false);
        }

        return CustomerAccountPayments
            .FromSqlInterpolated($@"
                SELECT ranked.id, ranked.tenant_id, ranked.customer_id, ranked.branch_id, ranked.amount,
                       ranked.payment_mode, ranked.payment_account_id, ranked.payment_date, ranked.reference, ranked.notes,
                       ranked.received_by, ranked.created_at, ranked.device_id, ranked.operation_id, ranked.idempotency_key
                FROM (
                    SELECT p.*,
                           ROW_NUMBER() OVER (PARTITION BY p.customer_id ORDER BY p.created_at DESC, p.id DESC) AS rn
                    FROM public.customer_account_payments p
                    WHERE p.tenant_id = {tenantId}
                      AND p.customer_id = ANY({customerIds})
                ) ranked
                WHERE ranked.rn <= {limitPerCustomer}")
            .IgnoreQueryFilters()
            .AsNoTracking();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasDefaultSchema("public");
        // Entity configurations are added via IEntityTypeConfiguration<T> classes applied
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(MuhaasibDbContext).Assembly);
        QueryFilters.ApplyAll(modelBuilder, () => _scope);
    }
}
