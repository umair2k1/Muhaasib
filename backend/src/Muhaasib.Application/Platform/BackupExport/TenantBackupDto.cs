using System.Text.Json.Serialization;

namespace Muhaasib.Application.Platform.BackupExport;

public record TenantBackupDto(
    string SchemaVersion, // "2.0" - bump this any time the backup shape changes incompatibly
    DateTimeOffset ExportedAt,
    Guid TenantId,
    object Tenant, object[] Branches, object[] Settings,
    object[] Users, object[] Roles, object[] RolePermissions, object[] UserBranches, object[] UserRoleAssignments,
    object[] Products, object[] BranchInventories, object[] Purchases, object[] InventoryImeis, object[] InventoryMovements,
    object[] Sales, object[] SaleItems, object[] CustomerPayments,
    object[] Customers, object[] CustomerLedgerEntries,
    object[] Suppliers, object[] SupplierTransactions, object[] SupplierLedgerEntries,
    object[] SupplierReturns, object[] SupplierReturnItems,
    object[] Expenses,
    object[] Liabilities, object[] LiabilityPayments,
    object[]? LocationTypes = null, object[]? ApprovalRequests = null, object[]? InvoiceSequences = null,
    object[]? InventoryTransfers = null, object[]? ImportBatches = null, object[]? Devices = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object[]? ClientDiagnosticReports = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object[]? IdempotencyKeys = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object[]? TenantEncryptionKeys = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object[]? WarrantyRegistrations = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object[]? InventoryTransferReceipts = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object[]? InventoryTransferDiscrepancies = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object[]? StockCountSessions = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object[]? StockCountLines = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object[]? PendingStockDiscrepancies = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object[]? ProductVariants = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object[]? CustomerAccountPayments = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object[]? CustomerPaymentAllocations = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object[]? CustomerPaymentAllocationReversals = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object[]? PaymentReminders = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object[]? DocumentAttachments = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object[]? ExpenseCategories = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object[]? ApprovalThresholds = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object[]? WasooliAssignments = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object[]? WasooliCollections = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object[]? WasooliDeposits = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object[]? WorkerCashLedgerEntries = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object[]? EmployeeAdvances = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object[]? EmployeeAdvanceLedgerEntries = null
);
