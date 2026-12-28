using System.Text.Json;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Documents;
using Muhaasib.Domain.FinanceOps;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.OpeningBalances;
using Muhaasib.Domain.Platform;
using Muhaasib.Domain.Purchasing;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Savings;
using Muhaasib.Domain.Security;
using Muhaasib.Domain.Suppliers;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Domain.Wasooli;

namespace Muhaasib.Application.Platform.BackupExport;

public class ExportTenantDataHandler : IRequestHandler<ExportTenantDataCommand, TenantBackupDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IObjectStorageService _objectStorage;
    private readonly IBusinessClock _clock;
    private readonly ObjectStorageOptions _storageOptions;

    public ExportTenantDataHandler(
        IAppDbContext db,
        IAccessScope scope,
        IObjectStorageService objectStorage,
        IBusinessClock clock,
        IOptions<ObjectStorageOptions>? storageOptions = null)
    {
        _db = db;
        _scope = scope;
        _objectStorage = objectStorage;
        _clock = clock;
        _storageOptions = storageOptions?.Value ?? new ObjectStorageOptions();
    }

    public async Task<TenantBackupDto> Handle(ExportTenantDataCommand request, CancellationToken ct)
    {
        var tenantId = _scope.TenantId;
        // Full tenant export must include all branches' data regardless of the exporting user's branch scope.
        // Lift the branch restriction at the database RLS level for this transaction while keeping tenant_id strictly pinned.
        await _db.ExecuteRawSqlAsync("SET LOCAL app.all_branches = 'true'", Array.Empty<object>(), ct);


        var tenantDto = await _db.Set<Tenant>().IgnoreQueryFilters()
            .Where(t => t.Id == tenantId)
            .AsNoTracking()
            .Select(t => new BackupTenantDto(
                t.Id, t.Name, t.Subdomain, t.IsActive, t.Timezone, t.FeaturesJson, t.CreatedAt
            ))
            .FirstOrDefaultAsync(ct);

        var locationTypes = await _db.Set<LocationTypeDefinition>().IgnoreQueryFilters()
            .Where(lt => lt.TenantId == tenantId)
            .AsNoTracking()
            .Select(lt => new BackupLocationTypeDto(
                lt.Id, lt.TenantId, lt.Code, lt.Name, lt.MaintainsCashBalance, lt.HoldsInventory, lt.IsBuiltIn, lt.IsActive, lt.CreatedAt
            ))
            .ToArrayAsync(ct);

        var branches = await _db.Set<Branch>().IgnoreQueryFilters()
            .Where(b => b.TenantId == tenantId)
            .AsNoTracking()
            .Select(b => new BackupBranchDto(
                b.Id, b.TenantId, b.Code, b.Name, b.Address, b.Phone, b.Email, b.Gstin, b.IsActive, b.CreatedAt,
                b.LocationType, b.MaintainsCashBalance, b.HoldsInventory, b.LocationTypeId
            ))
            .ToArrayAsync(ct);

        // Left-join branches because Setting's EF logical PK marks BranchId non-nullable even though tenant-wide rows have branch_id IS NULL.
        var settings = await (
            from s in _db.Set<Setting>().IgnoreQueryFilters().AsNoTracking()
            join b in _db.Set<Branch>().IgnoreQueryFilters().AsNoTracking()
                on s.BranchId equals b.Id into branchGroup
            from b in branchGroup.DefaultIfEmpty()
            where s.TenantId == tenantId
            select new BackupSettingDto(
                s.TenantId,
                b == null ? null : (Guid?)b.Id,
                s.Key,
                s.ValueJson
            )
        ).ToArrayAsync(ct);

        var users = await _db.Set<User>().IgnoreQueryFilters()
            .Where(u => u.TenantId == tenantId)
            .AsNoTracking()
            .Select(u => new BackupUserDto(
                u.Id, u.TenantId, u.Email, u.PasswordHash, u.DisplayName, u.TokenVersion, u.IsActive, u.CreatedAt
            ))
            .ToArrayAsync(ct);

        var roles = await _db.Set<Role>().IgnoreQueryFilters()
            .Where(r => r.TenantId == tenantId)
            .AsNoTracking()
            .Select(r => new BackupRoleDto(
                r.Id, r.TenantId, r.Name, r.IsOwner
            ))
            .ToArrayAsync(ct);

        var roleIds = roles.Select(r => r.Id).ToList();
        var rolePermissions = await _db.Set<RolePermission>().IgnoreQueryFilters()
            .Where(rp => roleIds.Contains(rp.RoleId))
            .AsNoTracking()
            .Select(rp => new BackupRolePermissionDto(
                rp.RoleId, rp.PermissionCode
            ))
            .ToArrayAsync(ct);

        var userIds = users.Select(u => u.Id).ToList();
        var userBranches = await _db.Set<UserBranch>().IgnoreQueryFilters()
            .Where(ub => userIds.Contains(ub.UserId))
            .AsNoTracking()
            .Select(ub => new BackupUserBranchDto(
                ub.UserId, ub.BranchId, ub.IsDefault
            ))
            .ToArrayAsync(ct);

        var userRoleAssignments = await (
            from ura in _db.Set<UserRoleAssignment>().IgnoreQueryFilters().AsNoTracking()
            where userIds.Contains(ura.UserId)
            join b in _db.Set<Branch>().IgnoreQueryFilters().AsNoTracking() on ura.BranchId equals b.Id into branchGroup
            from b in branchGroup.DefaultIfEmpty()
            select new BackupUserRoleAssignmentDto(
                ura.UserId, ura.RoleId, (Guid?)b.Id
            )
        ).ToArrayAsync(ct);

        var products = await _db.Set<Product>().IgnoreQueryFilters()
            .Where(p => p.TenantId == tenantId)
            .AsNoTracking()
            .Select(p => new BackupProductDto(
                p.Id, p.TenantId, p.Name, p.Category, p.SellPrice, p.PurchasePrice, p.GstRate,
                p.IsTaxable, p.HsnCode, p.Description, p.IsActive, p.CreatedAt,
                p.IsSerialized, p.WarrantyMonths, p.RequiresSerialForWarranty,
                p.SavingsSpecialPrice,
                p.UnitOfMeasure, p.AllowDecimalQty, p.SecondaryUnitOfMeasure, p.SecondaryToBaseFactor,
                p.Mrp, p.ExchangePrice, p.CategoryId
            ))
            .ToArrayAsync(ct);

        var productCategories = await _db.Set<ProductCategory>().IgnoreQueryFilters()
            .Where(c => c.TenantId == tenantId)
            .AsNoTracking()
            .OrderBy(c => c.CreatedAt)
            .ThenBy(c => c.Id)
            .Select(c => new BackupProductCategoryDto(
                c.Id, c.TenantId, c.Name, c.Description, c.IsActive, c.CreatedAt
            ))
            .ToArrayAsync(ct);

        var categoryAttributes = await _db.Set<CategoryAttribute>().IgnoreQueryFilters()
            .Where(a => a.TenantId == tenantId)
            .AsNoTracking()
            .OrderBy(a => a.CategoryId)
            .ThenBy(a => a.SortOrder)
            .ThenBy(a => a.Id)
            .Select(a => new BackupCategoryAttributeDto(
                a.Id, a.TenantId, a.CategoryId, a.Key, a.Name, a.DataType, a.IsRequired,
                a.Unit, a.AllowedValues.ToArray(), a.SortOrder, a.CreatedAt
            ))
            .ToArrayAsync(ct);

        var productBarcodes = await _db.Set<ProductBarcode>().IgnoreQueryFilters()
            .Where(b => b.TenantId == tenantId)
            .AsNoTracking()
            .OrderBy(b => b.CreatedAt)
            .ThenBy(b => b.Id)
            .Select(b => new BackupProductBarcodeDto(
                b.Id, b.TenantId, b.ProductId, b.ProductVariantId, b.Barcode, b.NormalizedBarcode,
                b.BarcodeType, b.Format, b.IsPrimary, b.CreatedAt, b.CreatedByUserId
            ))
            .ToArrayAsync(ct);

        var branchInventories = await _db.Set<BranchInventory>().IgnoreQueryFilters()
            .Where(bi => bi.TenantId == tenantId)
            .AsNoTracking()
            .Select(bi => new BackupBranchInventoryDto(
                bi.Id, bi.TenantId, bi.BranchId, bi.ProductId, bi.StockQty, bi.CostPrice,
                bi.SellPriceOverride, bi.LowStockThreshold, bi.InTransitQty, bi.DamagedQty,
                bi.ProductVariantId
            ))
            .ToArrayAsync(ct);

        var purchaseInvoices = await _db.Set<PurchaseInvoice>().IgnoreQueryFilters()
            .Where(pi => pi.TenantId == tenantId)
            .AsNoTracking()
            .Select(pi => new BackupPurchaseInvoiceDto(
                pi.Id, pi.TenantId, pi.BranchId, pi.SupplierId,
                pi.SupplierName, pi.SupplierPhone, pi.SupplierAddress, pi.SupplierGstin,
                pi.SellerName, pi.SellerPhone, pi.SellerAddress,
                pi.SupplierInvoiceNo, pi.NormalizedSupplierInvoiceNo, pi.FinancialYear,
                pi.PurchaseDate, pi.DocumentClassification, pi.PlaceOfSupplyStateCode, pi.IsInterState, pi.ImportBatchId,
                pi.Subtotal, pi.LineDiscountTotal, pi.Freight, pi.PurchaseDiscount, pi.NonCreditableTax, pi.OtherAdjustments,
                pi.CreditableTaxTotal, pi.LineNonCreditableTaxTotal, pi.NonCreditableTaxTotal, pi.TotalTax,
                pi.TotalCgst, pi.TotalSgst, pi.TotalIgst, pi.TotalLandedCost, pi.TotalAmount,
                pi.PrintedBillTotal, pi.RoundOffVariance,
                pi.AmountPaid, pi.OutstandingAmount, pi.PaymentMode, pi.PaymentAccountId,
                pi.SupplierPaymentApprovalRequestId,
                pi.ReclassifiedByUserId, pi.ReclassifiedAt, pi.ReclassificationReason,
                pi.DuplicateOverrideByUserId, pi.DuplicateOverrideAt, pi.DuplicateOverrideReason,
                pi.CreatedBy, pi.CreatedAt, pi.DeviceId, pi.OperationId,
                pi.SourceExtractionDraftId, pi.SourceAttachmentId
            ))
            .ToArrayAsync(ct);

        var purchaseExtractionDrafts = await _db.Set<PurchaseExtractionDraft>().IgnoreQueryFilters()
            .Where(d => d.TenantId == tenantId)
            .AsNoTracking()
            .OrderBy(d => d.CreatedAt)
            .ThenBy(d => d.Id)
            .Select(d => new BackupPurchaseExtractionDraftDto(
                d.Id, d.TenantId, d.BranchId, d.SourceAttachmentId,
                d.ExtractionSource, d.ExtractionEngine, d.ExtractionEngineVersion, d.OnDeviceProcessed,
                d.Status, d.ExtractedPayloadJson, d.ReviewedPayloadJson, d.RawOcrText,
                d.SupplierInvoiceNo, d.SupplierName, d.PurchaseDate,
                d.LineCount, d.UncertainLineCount, d.UnmatchedLineCount,
                d.HasUncertainMatches, d.AllUncertainLinesResolved, d.ComputedTotalAmount,
                d.CreatedByUserId, d.CreatedByDeviceId, d.OperationId, d.CreatedAt,
                d.ReviewedByUserId, d.ReviewedByDeviceId, d.ReviewedAt,
                d.ConfirmedByUserId, d.ConfirmedByDeviceId, d.ConfirmedAt, d.PostedPurchaseInvoiceId,
                d.RejectedByUserId, d.RejectedByDeviceId, d.RejectedAt, d.RejectionReason
            ))
            .ToArrayAsync(ct);

        var purchases = await _db.Set<Purchase>().IgnoreQueryFilters()
            .Where(p => p.TenantId == tenantId)
            .AsNoTracking()
            .Select(p => new BackupPurchaseDto(
                p.Id, p.TenantId, p.BranchId, p.ProductId, p.Qty, p.PurchaseRate, p.SupplierId,
                p.SupplierName, p.SupplierPhone, p.SupplierAddress, p.SellerName, p.SellerPhone,
                p.SellerAddress, p.SupplierInvoiceNo, p.ImportBatchId, p.PurchaseDate, p.CreatedBy, p.CreatedAt,
                p.DeviceId, p.OperationId, p.TotalAmount, p.AmountPaid, p.OutstandingAmount, p.PaymentMode, p.PaymentAccountId,
                p.DocumentClassification, p.ReclassifiedByUserId, p.ReclassifiedAt, p.ReclassificationReason,
                p.SupplierPaymentApprovalRequestId,
                p.PurchaseInvoiceId, p.LineNumber, p.ProductVariantId,
                p.LineDiscount, p.LineSubtotal, p.HsnCode, p.GstRate, p.IsTaxCreditable,
                p.Cgst, p.Sgst, p.Igst, p.CreditableTax, p.LineNonCreditableTax, p.AllocatedNonCreditableTax,
                p.Freight, p.PurchaseDiscount, p.NonCreditableTax, p.OtherAdjustments,
                p.TotalLandedCost, p.RecognizedUnitCost
            ))
            .ToArrayAsync(ct);

        var inventoryImeis = await _db.Set<InventoryImei>().IgnoreQueryFilters()
            .Where(i => i.TenantId == tenantId)
            .AsNoTracking()
            .Select(i => new BackupInventoryImeiDto(
                i.Id, i.TenantId, i.BranchId, i.ProductId, i.PurchaseId, i.Imei, i.Status,
                i.SaleId, i.SaleItemId, i.ReturnId, i.PurchaseDate, i.PurchasePrice, i.CreatedAt
            ))
            .ToArrayAsync(ct);

        var inventoryMovements = await _db.Set<InventoryMovement>().IgnoreQueryFilters()
            .Where(m => m.TenantId == tenantId)
            .AsNoTracking()
            .Select(m => new BackupInventoryMovementDto(
                m.Id, m.TenantId, m.BranchId, m.ProductId, m.ImeiId, m.MovementType, m.QtyDelta,
                m.UnitCost, m.RefType, m.RefId, m.CreatedAt, m.CreatedBy, m.DeviceId, m.OperationId
            ))
            .ToArrayAsync(ct);

        var sales = await _db.Set<Sale>().IgnoreQueryFilters()
            .Where(s => s.TenantId == tenantId)
            .AsNoTracking()
            .Select(s => new BackupSaleDto(
                s.Id, s.TenantId, s.BranchId, s.InvoiceNumber, s.InvoiceType, s.SaleDate,
                s.CustomerId, s.CustomerName, s.CustomerGstin, s.TotalTaxable, s.TotalCgst,
                s.TotalSgst, s.GrandTotal, s.Discount, s.AmountPaid, s.Status, s.PaymentMode,
                s.GiftDetailsJson, s.Description, s.Irn, s.IrnAckNo, s.IrnQrData, s.CreatedBy,
                s.CreatedAt, s.ConvertedFromEstimateId, s.LinkedTaxInvoiceId, s.DeviceId, s.OperationId,
                s.CreditLimitApprovalRequestId, s.DueDate,
                s.SavingsBenefitDiscountAmount, s.SavingsBenefitPercent, s.SavingsStackOverrideApprovalRequestId,
                s.TotalIgst, s.PlaceOfSupplyStateCode
            ))
            .ToArrayAsync(ct);

        var saleItems = await _db.Set<SaleItem>().IgnoreQueryFilters()
            .Where(si => si.TenantId == tenantId)
            .AsNoTracking()
            .Select(si => new BackupSaleItemDto(
                si.Id, si.TenantId, si.SaleId, si.ProductId, si.ItemName, si.Category,
                si.Qty, si.PricePerUnit, si.PurchasePriceSnapshot, si.HsnSnapshot,
                si.IsGift, si.Taxable, si.Cgst, si.Sgst, si.Imei, si.SerialStatus,
                si.ListPricePerUnit, si.DiscountAmount, si.DiscountPercent,
                si.IsSavingsSpecialPriceApplied, si.SavingsSpecialPriceSnapshot,
                si.UnitOfMeasureSnapshot, si.EnteredQty, si.EnteredUnit,
                si.Igst, si.GstRateSnapshot
            ))
            .ToArrayAsync(ct);

        var warrantyRegistrations = await _db.Set<WarrantyRegistration>().IgnoreQueryFilters()
            .Where(w => w.TenantId == tenantId)
            .AsNoTracking()
            .Select(w => new BackupWarrantyRegistrationDto(
                w.Id, w.TenantId, w.BranchId, w.SaleId, w.SaleItemId, w.UnitIndex,
                w.ProductId, w.ProductVariantId, w.CustomerId, w.CustomerNameSnapshot,
                w.InventoryImeiId, w.SerialNumber, w.SerialStatus, w.WarrantyStatus,
                w.WarrantyMonths, w.RequiresSerialForWarranty, w.WarrantyStartDate, w.WarrantyEndDate,
                w.SerialRegisteredByUserId, w.SerialRegisteredAt, w.WarrantyActivatedByUserId, w.WarrantyActivatedAt,
                w.LastUpdatedByUserId, w.LastUpdatedAt, w.CreatedAt
            ))
            .ToArrayAsync(ct);

        var customerPayments = await _db.Set<CustomerPayment>().IgnoreQueryFilters()
            .Where(cp => cp.TenantId == tenantId)
            .AsNoTracking()
            .Select(cp => new BackupCustomerPaymentDto(
                cp.Id, cp.TenantId, cp.SaleId, cp.Amount, cp.PaymentMode, cp.PaymentDate,
                cp.ReceivedBy, cp.CreatedAt, cp.DeviceId, cp.OperationId, cp.IdempotencyKey,
                cp.PaymentAccountId
            ))
            .ToArrayAsync(ct);

        var customerAccountPayments = await _db.Set<CustomerAccountPayment>().IgnoreQueryFilters()
            .Where(cap => cap.TenantId == tenantId)
            .AsNoTracking()
            .Select(cap => new BackupCustomerAccountPaymentDto(
                cap.Id, cap.TenantId, cap.CustomerId, cap.BranchId, cap.Amount, cap.PaymentMode,
                cap.PaymentDate, cap.Reference, cap.Notes, cap.ReceivedBy, cap.CreatedAt,
                cap.DeviceId, cap.OperationId, cap.IdempotencyKey, cap.PaymentAccountId
            ))
            .ToArrayAsync(ct);

        var customerPaymentAllocations = await _db.Set<CustomerPaymentAllocation>().IgnoreQueryFilters()
            .Where(cpa => cpa.TenantId == tenantId)
            .AsNoTracking()
            .Select(cpa => new BackupCustomerPaymentAllocationDto(
                cpa.Id, cpa.TenantId, cpa.CustomerId, cpa.CustomerAccountPaymentId, cpa.SaleId,
                cpa.SourceBranchId, cpa.TargetBranchId, cpa.AllocationBatchId, cpa.Amount,
                cpa.AllocationType, cpa.AllocationDate, cpa.AllocatedBy, cpa.Notes, cpa.CreatedAt,
                cpa.DeviceId, cpa.OperationId, cpa.IdempotencyKey, cpa.CustomerUdhaariId
            ))
            .ToArrayAsync(ct);

        var customerPaymentAllocationReversals = await _db.Set<CustomerPaymentAllocationReversal>().IgnoreQueryFilters()
            .Where(r => r.TenantId == tenantId)
            .AsNoTracking()
            .Select(r => new BackupCustomerPaymentAllocationReversalDto(
                r.Id, r.TenantId, r.CustomerId, r.CustomerPaymentAllocationId, r.CustomerAccountPaymentId,
                r.SaleId, r.SourceBranchId, r.TargetBranchId, r.Amount, r.ReversalDate, r.Reason,
                r.ReversedBy, r.CreatedAt, r.CustomerUdhaariId
            ))
            .ToArrayAsync(ct);

        var paymentReminders = await _db.Set<PaymentReminder>().IgnoreQueryFilters()
            .Where(r => r.TenantId == tenantId)
            .AsNoTracking()
            .Select(r => new BackupPaymentReminderDto(
                r.Id, r.TenantId, r.CustomerId, r.BranchId, r.SaleId, r.Channel,
                r.AmountDueSnapshot, r.DueDateSnapshot, r.Notes, r.SentByUserId,
                r.SentDate, r.SentAt, r.DeviceId, r.OperationId, r.IdempotencyKey, r.CustomerUdhaariId
            ))
            .ToArrayAsync(ct);

        var customerUdhaari = await _db.Set<CustomerUdhaari>().IgnoreQueryFilters()
            .Where(u => u.TenantId == tenantId)
            .AsNoTracking()
            .Select(u => new BackupCustomerUdhaariDto(
                u.Id, u.TenantId, u.BranchId, u.CustomerId, u.UdhaariNumber, u.UdhaariType,
                u.Amount, u.EntryDate, u.DueDate, u.Notes, u.Reference, u.PaymentMode,
                u.PaymentAccountId, u.ApprovalRequestId, u.CreditLimitApprovalOverride,
                u.CreatedBy, u.CreatedAt, u.DeviceId, u.OperationId, u.IdempotencyKey
            ))
            .ToArrayAsync(ct);

        var customerUdhaariReversals = await _db.Set<CustomerUdhaariReversal>().IgnoreQueryFilters()
            .Where(r => r.TenantId == tenantId)
            .AsNoTracking()
            .Select(r => new BackupCustomerUdhaariReversalDto(
                r.Id, r.TenantId, r.BranchId, r.CustomerId, r.CustomerUdhaariId,
                r.Amount, r.ReversalDate, r.Reason, r.PaymentAccountId,
                r.ReversedBy, r.ReversedAt, r.DeviceId, r.OperationId, r.IdempotencyKey
            ))
            .ToArrayAsync(ct);

        var customers = await _db.Set<Customer>().IgnoreQueryFilters()
            .Where(c => c.TenantId == tenantId)
            .AsNoTracking()
            .Select(c => new BackupCustomerDto(
                c.Id, c.TenantId, c.Name, c.Phone, c.Gstin, c.TotalPurchases, c.CreditLimit, c.CreatedAt,
                c.Address, c.Labels.ToArray(), c.CreditLimitBreachMode
            ))
            .ToArrayAsync(ct);

        var customerLedgerEntries = await _db.Set<CustomerLedgerEntry>().IgnoreQueryFilters()
            .Where(cle => cle.TenantId == tenantId)
            .AsNoTracking()
            .Select(cle => new BackupCustomerLedgerEntryDto(
                cle.Id, cle.TenantId, cle.CustomerId, cle.SaleId, cle.EntryType,
                cle.Debit, cle.Credit, cle.BranchId, cle.EntryDate, cle.RefId, cle.CreatedAt,
                cle.CustomerUdhaariId
            ))
            .ToArrayAsync(ct);

        var suppliers = await _db.Set<Supplier>().IgnoreQueryFilters()
            .Where(s => s.TenantId == tenantId)
            .AsNoTracking()
            .Select(s => new BackupSupplierDto(
                s.Id, s.TenantId, s.Name, s.Phone, s.Address, s.BrandOrCategory, s.Notes, s.CreatedAt, s.Gstin
            ))
            .ToArrayAsync(ct);

        var supplierTransactions = await _db.Set<SupplierTransaction>().IgnoreQueryFilters()
            .Where(st => st.TenantId == tenantId)
            .AsNoTracking()
            .Select(st => new BackupSupplierTransactionDto(
                st.Id, st.TenantId, st.SupplierId, st.BranchId, st.Type, st.Amount,
                st.PaymentMode, st.ReferenceNo, st.TxnDate, st.Notes, st.CreatedBy, st.CreatedAt,
                st.DeviceId, st.OperationId, st.PaymentAccountId, st.ApprovalRequestId
            ))
            .ToArrayAsync(ct);

        var supplierLedgerEntries = await _db.Set<SupplierLedgerEntry>().IgnoreQueryFilters()
            .Where(sle => sle.TenantId == tenantId)
            .AsNoTracking()
            .Select(sle => new BackupSupplierLedgerEntryDto(
                sle.Id, sle.TenantId, sle.SupplierId, sle.BranchId, sle.EntryType,
                sle.Debit, sle.Credit, sle.EntryDate, sle.RefId, sle.CreatedAt
            ))
            .ToArrayAsync(ct);

        var supplierReturns = await _db.Set<SupplierReturn>().IgnoreQueryFilters()
            .Where(sr => sr.TenantId == tenantId)
            .AsNoTracking()
            .Select(sr => new BackupSupplierReturnDto(
                sr.Id, sr.TenantId, sr.BranchId, sr.ReturnNumber, sr.ReturnDate,
                sr.SupplierId, sr.SupplierPhone, sr.SupplierAddress, sr.TotalQty,
                sr.TotalAmount, sr.SettlementType, sr.Reason, sr.Notes, sr.CreatedBy, sr.CreatedAt,
                sr.DeviceId, sr.OperationId
            ))
            .ToArrayAsync(ct);

        var supplierReturnItems = await _db.Set<SupplierReturnItem>().IgnoreQueryFilters()
            .Where(sri => sri.TenantId == tenantId)
            .AsNoTracking()
            .Select(sri => new BackupSupplierReturnItemDto(
                sri.Id, sri.TenantId, sri.ReturnId, sri.ProductId, sri.ItemName,
                sri.Qty, sri.PurchasePrice, sri.ReturnRate, sri.LineTotal, sri.ImeiNumbers
            ))
            .ToArrayAsync(ct);

        var expenseCategories = await _db.Set<ExpenseCategory>().IgnoreQueryFilters()
            .Where(ec => ec.TenantId == tenantId)
            .AsNoTracking()
            .Select(ec => new BackupExpenseCategoryDto(
                ec.Id, ec.TenantId, ec.Name, ec.IsActive, ec.CreatedAt, ec.UpdatedAt
            ))
            .ToArrayAsync(ct);

        var expenses = await _db.Set<Expense>().IgnoreQueryFilters()
            .Where(e => e.TenantId == tenantId)
            .AsNoTracking()
            .Select(e => new BackupExpenseDto(
                e.Id, e.TenantId, e.BranchId, e.Description, e.Amount, e.Category,
                e.ExpenseDate, e.Notes, e.CreatedBy, e.CreatedAt, e.DeviceId, e.OperationId,
                e.CategoryId, e.PaymentMode, e.PaymentAccountId, e.ApprovalRequestId
            ))
            .ToArrayAsync(ct);

        var liabilities = await _db.Set<Liability>().IgnoreQueryFilters()
            .Where(l => l.TenantId == tenantId)
            .AsNoTracking()
            .Select(l => new BackupLiabilityDto(
                l.Id, l.TenantId, l.Title, l.Type, l.LenderName, l.TotalPrincipal,
                l.DueDate, l.Status, l.Notes, l.CreatedAt
            ))
            .ToArrayAsync(ct);

        var liabilityPayments = await _db.Set<LiabilityPayment>().IgnoreQueryFilters()
            .Where(lp => lp.TenantId == tenantId)
            .AsNoTracking()
            .Select(lp => new BackupLiabilityPaymentDto(
                lp.Id, lp.TenantId, lp.LiabilityId, lp.Amount, lp.PaymentMode,
                lp.PaymentDate, lp.Notes, lp.CreatedAt, lp.DeviceId, lp.OperationId,
                lp.PaymentAccountId
            ))
            .ToArrayAsync(ct);

        var approvalRequests = await _db.Set<ApprovalRequest>().IgnoreQueryFilters()
            .Where(ar => ar.TenantId == tenantId)
            .AsNoTracking()
            .Select(ar => new BackupApprovalRequestDto(
                ar.Id, ar.TenantId, ar.BranchId, ar.OperationType, ar.EntityType, ar.EntityId,
                ar.RequesterUserId, ar.RequesterDeviceId, ar.RequestedAt, ar.RequestedValue, ar.BaselineValue,
                ar.RequestReason, ar.MetadataJson, ar.Decision, ar.ApproverUserId, ar.ApproverDeviceId,
                ar.DecidedAt, ar.DecisionComment
            ))
            .ToArrayAsync(ct);

        var approvalThresholds = await _db.Set<ApprovalThreshold>().IgnoreQueryFilters()
            .Where(t => t.TenantId == tenantId)
            .AsNoTracking()
            .Select(t => new BackupApprovalThresholdDto(
                t.Id, t.TenantId, t.OperationType, t.WorkerUserId, t.ThresholdAmount, t.UpdatedByUserId, t.UpdatedAt
            ))
            .ToArrayAsync(ct);

        var invoiceSequences = await _db.Set<InvoiceSequence>().IgnoreQueryFilters()
            .Where(s => s.TenantId == tenantId)
            .AsNoTracking()
            .Select(s => new BackupInvoiceSequenceDto(
                s.TenantId, s.BranchId, s.SeriesKey, s.LastSeq
            ))
            .ToArrayAsync(ct);

        var inventoryTransfers = await _db.Set<InventoryTransfer>().IgnoreQueryFilters()
            .Where(it => it.TenantId == tenantId)
            .AsNoTracking()
            .Select(it => new BackupInventoryTransferDto(
                it.Id, it.TenantId, it.FromBranchId, it.ToBranchId, it.ProductId,
                it.Qty, it.Status, it.ImeiIds, it.CreatedBy, it.CreatedAt, it.ReceivedBy, it.ReceivedAt,
                it.DeviceId, it.OperationId, it.ReceivedDeviceId, it.ReceivedOperationId,
                it.ProductVariantId, it.UnitCost, it.ReceivedQty, it.DamagedQty, it.ShortQty,
                it.DispatchedBy, it.DispatchedAt, it.ClosedBy, it.ClosedAt, it.CloseReason
            ))
            .ToArrayAsync(ct);

        var inventoryTransferReceipts = await _db.Set<InventoryTransferReceipt>().IgnoreQueryFilters()
            .Where(r => r.TenantId == tenantId)
            .AsNoTracking()
            .Select(r => new BackupInventoryTransferReceiptDto(
                r.Id, r.TenantId, r.TransferId, r.BranchId, r.ReceivedQty, r.DamagedQty, r.ShortQty,
                r.Notes, r.ReceivedBy, r.ReceivedAt, r.DeviceId, r.OperationId
            ))
            .ToArrayAsync(ct);

        var inventoryTransferDiscrepancies = await _db.Set<InventoryTransferDiscrepancy>().IgnoreQueryFilters()
            .Where(d => d.TenantId == tenantId)
            .AsNoTracking()
            .Select(d => new BackupInventoryTransferDiscrepancyDto(
                d.Id, d.TenantId, d.TransferId, d.TransferReceiptId, d.FromBranchId, d.ToBranchId,
                d.ProductId, d.ProductVariantId, d.DiscrepancyType, d.Qty, d.UnitCost, d.Reason,
                d.RecordedBy, d.RecordedAt, d.DeviceId, d.OperationId
            ))
            .ToArrayAsync(ct);

        var importBatches = await _db.Set<ImportBatch>().IgnoreQueryFilters()
            .Where(ib => ib.TenantId == tenantId)
            .AsNoTracking()
            .Select(ib => new BackupImportBatchDto(
                ib.Id, ib.TenantId, ib.BranchId, ib.SourceType, ib.SourceRef,
                ib.Status, ib.RecordCounts, ib.CreatedBy, ib.CreatedAt
            ))
            .ToArrayAsync(ct);

        var devices = await _db.Set<Device>().IgnoreQueryFilters()
            .Where(d => d.TenantId == tenantId)
            .AsNoTracking()
            .Select(d => new BackupDeviceDto(
                d.Id, d.TenantId, d.DeviceId, d.FriendlyName, d.Platform, d.Status,
                d.RequestedByUserId, d.EnrolledAt, d.ApprovedByUserId, d.ApprovedAt,
                d.RevokedByUserId, d.RevokedAt, d.RevocationReason
            ))
            .ToArrayAsync(ct);

        var clientDiagnosticReports = await _db.Set<ClientDiagnosticReport>().IgnoreQueryFilters()
            .Where(r => r.TenantId == tenantId)
            .AsNoTracking()
            .Select(r => new BackupClientDiagnosticReportDto(
                r.Id, r.TenantId, r.BranchId, r.UserId, r.DeviceId, r.CorrelationId, r.OperationId,
                r.Severity, r.Category, r.Module, r.Action, r.AppVersion, r.ErrorCode,
                r.Message, r.StackTrace, r.SyncState, r.RetryCount, r.MetadataJson,
                r.OccurredAt, r.UploadedAt
            ))
            .ToArrayAsync(ct);

        var idempotencyKeys = await _db.Set<IdempotencyRecord>().IgnoreQueryFilters()
            .Where(ik => ik.TenantId == tenantId
                && ik.Endpoint != "tenant.import"
                && ik.ResponseBodyJson != null)
            .AsNoTracking()
            .Select(ik => new BackupIdempotencyKeyDto(
                ik.TenantId, ik.UserId, ik.Key, ik.Endpoint, ik.RequestHash,
                ik.ResponseStatus, ik.ResponseBodyJson!, ik.CreatedAt, ik.OperationId, ik.EffectRef
            ))
            .ToArrayAsync(ct);

        var encryptionKeys = await _db.Set<TenantEncryptionKey>().IgnoreQueryFilters()
            .Where(k => k.TenantId == tenantId)
            .AsNoTracking()
            .OrderBy(k => k.KeyVersion)
            .Select(k => new BackupTenantEncryptionKeyDto(
                k.Id, k.TenantId, k.KeyVersion, k.Algorithm, k.Status, k.MasterKeyId,
                k.KeyFingerprint, k.ServerWrappedKey, k.RecoveryWrappedKey, k.RecoveryKdfSalt, k.RecoveryKdfParams,
                k.CreatedByUserId, k.CreatedByDeviceId, k.CreatedAt,
                k.RotatedByUserId, k.RotatedAt, k.RevokedByUserId, k.RevokedAt, k.RevocationReason
            ))
            .ToArrayAsync(ct);

        var stockCountSessions = await _db.Set<StockCountSession>().IgnoreQueryFilters()
            .Where(s => s.TenantId == tenantId)
            .AsNoTracking()
            .Select(s => new BackupStockCountSessionDto(
                s.Id, s.TenantId, s.BranchId, s.CountNumber, s.Status, s.Notes,
                s.CreatedAt, s.CreatedBy, s.ReconciledAt, s.ReconciledBy,
                s.CancelledAt, s.CancelledBy, s.CancelReason, s.DeviceId, s.OperationId
            ))
            .ToArrayAsync(ct);

        var stockCountLines = await _db.Set<StockCountLine>().IgnoreQueryFilters()
            .Where(l => l.TenantId == tenantId)
            .AsNoTracking()
            .Select(l => new BackupStockCountLineDto(
                l.Id, l.TenantId, l.SessionId, l.ProductId, l.ProductVariantId,
                l.SystemQty, l.CountedQty, l.UnitCost, l.Notes
            ))
            .ToArrayAsync(ct);

        var pendingStockDiscrepancies = await _db.Set<PendingStockDiscrepancy>().IgnoreQueryFilters()
            .Where(d => d.TenantId == tenantId)
            .AsNoTracking()
            .Select(d => new BackupPendingStockDiscrepancyDto(
                d.Id, d.TenantId, d.BranchId, d.SaleId, d.SaleItemId, d.InvoiceNumber,
                d.ProductId, d.ProductVariantId, d.RequestedQty, d.AvailableQtyBeforeSale,
                d.ShortageQty, d.UnitCost, d.Status, d.IsOfflineSync, d.CreatedBy, d.CreatedAt,
                d.DeviceId, d.OperationId, d.ResolvedBy, d.ResolvedAt, d.ResolutionType,
                d.ResolutionNotes, d.AdjustmentQty, d.AdjustmentReferenceId
            ))
            .ToArrayAsync(ct);

        var productVariants = await _db.Set<ProductVariant>().IgnoreQueryFilters()
            .Where(v => v.TenantId == tenantId)
            .AsNoTracking()
            .Select(v => new BackupProductVariantDto(
                v.Id, v.TenantId, v.ProductId, v.Sku, v.Name, v.SellPrice, v.PurchasePrice,
                v.AttributeValues, v.IsDefault, v.IsActive, v.CreatedAt,
                v.WholesalePrice, v.MinimumSellingPrice, v.SavingsSpecialPrice,
                v.UnitOfMeasure, v.AllowDecimalQty, v.SecondaryUnitOfMeasure, v.SecondaryToBaseFactor,
                v.Mrp, v.ExchangePrice
            ))
            .ToArrayAsync(ct);

        var documentAttachments = await _db.Set<DocumentAttachment>().IgnoreQueryFilters()
            .Where(d => d.TenantId == tenantId)
            .AsNoTracking()
            .OrderBy(d => d.UploadedAt)
            .Select(d => new BackupDocumentAttachmentDto(
                d.Id, d.TenantId, d.BranchId, d.OwnerType, d.OwnerId, d.DocumentKind,
                d.OriginalFileName, d.ContentType, d.SizeBytes, d.PlaintextSha256,
                d.StorageBucket, d.StorageKey, d.StorageSha256,
                d.IsEncrypted, d.EncryptionKeyVersion, d.EncryptionEnvelopeVersion,
                d.UploadedByUserId, d.UploadedByDeviceId, d.OperationId, d.UploadedAt,
                d.Status, d.RemovedByUserId, d.RemovedByDeviceId, d.RemovedAt,
                d.RemovalReason, d.ReplacedByAttachmentId
            ))
            .ToArrayAsync(ct);

        var wasooliAssignments = await _db.Set<WasooliAssignment>().IgnoreQueryFilters()
            .Where(a => a.TenantId == tenantId)
            .AsNoTracking()
            .OrderBy(a => a.CreatedAt)
            .Select(a => new BackupWasooliAssignmentDto(
                a.Id, a.TenantId, a.WorkerUserId, a.CustomerId, a.BranchId,
                a.TargetAmount, a.DueDate, a.Notes, a.Status, a.AssignedByUserId,
                a.CreatedAt, a.UpdatedAt, a.CompletedAt, a.CancelledAt, a.CancelledByUserId, a.CancelReason
            ))
            .ToArrayAsync(ct);

        var wasooliCollections = await _db.Set<WasooliCollection>().IgnoreQueryFilters()
            .Where(c => c.TenantId == tenantId)
            .AsNoTracking()
            .OrderBy(c => c.CreatedAt)
            .Select(c => new BackupWasooliCollectionDto(
                c.Id, c.TenantId, c.CustomerAccountPaymentId, c.AssignmentId, c.CustomerId, c.BranchId,
                c.WorkerUserId, c.EnteredByUserId, c.Source, c.Amount, c.PaymentMode, c.CollectionDate,
                c.CreatedAt, c.Reference, c.Notes, c.DeviceId, c.OperationId, c.IdempotencyKey
            ))
            .ToArrayAsync(ct);

        var wasooliDeposits = await _db.Set<WasooliDeposit>().IgnoreQueryFilters()
            .Where(d => d.TenantId == tenantId)
            .AsNoTracking()
            .OrderBy(d => d.SubmittedAt)
            .Select(d => new BackupWasooliDepositDto(
                d.Id, d.TenantId, d.WorkerUserId, d.BranchId, d.DeclaredDepositAmount,
                d.VerifiedAmount, d.DiscrepancyAmount, d.Source, d.Status, d.DepositDate,
                d.SubmittedByUserId, d.SubmittedAt, d.VerifiedByUserId, d.VerifiedAt,
                d.Notes, d.VerificationNotes, d.DeviceId, d.OperationId, d.IdempotencyKey
            ))
            .ToArrayAsync(ct);

        var workerCashLedgerEntries = await _db.Set<WorkerCashLedgerEntry>().IgnoreQueryFilters()
            .Where(e => e.TenantId == tenantId)
            .AsNoTracking()
            .OrderBy(e => e.Id)
            .Select(e => new BackupWorkerCashLedgerEntryDto(
                e.Id, e.TenantId, e.WorkerUserId, e.BranchId, e.EntryType, e.Debit, e.Credit,
                e.EntryDate, e.CollectionId, e.DepositId, e.RefId, e.RecordedByUserId,
                e.CreatedAt, e.DeviceId, e.OperationId
            ))
            .ToArrayAsync(ct);

        var employeeAdvances = await _db.Set<EmployeeAdvance>().IgnoreQueryFilters()
            .Where(a => a.TenantId == tenantId)
            .AsNoTracking()
            .OrderBy(a => a.CreatedAt)
            .ThenBy(a => a.Id)
            .Select(a => new BackupEmployeeAdvanceDto(
                a.Id, a.TenantId, a.EmployeeUserId, a.BranchId, a.AdvanceType, a.PrincipalAmount,
                a.AdvanceDate, a.Status, a.Notes, a.CreatedByUserId, a.CreatedByDeviceId, a.CreatedAt,
                a.ApprovedByUserId, a.ApprovedByDeviceId, a.ApprovedAt, a.UpdatedAt,
                a.DisbursedByUserId, a.DisbursedByDeviceId, a.DisbursedAt, a.DisbursementDate,
                a.DisbursementPaymentMode, a.DisbursementPaymentAccountId, a.DisbursementReference,
                a.SettledAt, a.CancelledByUserId, a.CancelledByDeviceId, a.CancelledAt, a.CancelReason
            ))
            .ToArrayAsync(ct);

        var employeeAdvanceLedgerEntries = await _db.Set<EmployeeAdvanceLedgerEntry>().IgnoreQueryFilters()
            .Where(e => e.TenantId == tenantId)
            .AsNoTracking()
            .OrderBy(e => e.CreatedAt)
            .ThenBy(e => e.Id)
            .Select(e => new BackupEmployeeAdvanceLedgerEntryDto(
                e.Id, e.TenantId, e.AdvanceId, e.EmployeeUserId, e.BranchId, e.EntryType,
                e.Debit, e.Credit, e.EntryDate, e.RecordedByUserId, e.CreatedAt,
                e.PaymentMode, e.PaymentAccountId, e.LinkedExpenseId, e.ReversedEntryId,
                e.Reference, e.Notes, e.DeviceId, e.OperationId
            ))
            .ToArrayAsync(ct);

        var customerSavingsAccounts = await _db.Set<CustomerSavingsAccount>().IgnoreQueryFilters()
            .Where(a => a.TenantId == tenantId)
            .AsNoTracking()
            .OrderBy(a => a.EnrolledAt)
            .ThenBy(a => a.Id)
            .Select(a => new BackupCustomerSavingsAccountDto(
                a.Id, a.TenantId, a.CustomerId, a.Status, a.EnrolledAt, a.ClosedAt,
                a.CreatedByUserId, a.CreatedByDeviceId, a.UpdatedAt
            ))
            .ToArrayAsync(ct);

        var customerSavingsLedgerEntries = await _db.Set<CustomerSavingsLedgerEntry>().IgnoreQueryFilters()
            .Where(e => e.TenantId == tenantId)
            .AsNoTracking()
            .OrderBy(e => e.CreatedAt)
            .ThenBy(e => e.Id)
            .Select(e => new BackupCustomerSavingsLedgerEntryDto(
                e.Id, e.TenantId, e.SavingsAccountId, e.CustomerId, e.BranchId, e.EntryType,
                e.Debit, e.Credit, e.EntryDate, e.RecordedByUserId, e.CreatedAt,
                e.PaymentMode, e.PaymentAccountId, e.Reference, e.Notes, e.SaleId,
                e.CounterpartyCustomerId, e.TransferGroupId, e.ReversedEntryId, e.ApprovalRequestId,
                e.ApprovedByUserId, e.ApprovedByDeviceId, e.ApprovedAt, e.DeviceId, e.OperationId
            ))
            .ToArrayAsync(ct);

        var customerSavingsGifts = await _db.Set<CustomerSavingsGift>().IgnoreQueryFilters()
            .Where(g => g.TenantId == tenantId)
            .AsNoTracking()
            .OrderBy(g => g.CreatedAt)
            .ThenBy(g => g.Id)
            .Select(g => new BackupCustomerSavingsGiftDto(
                g.Id, g.TenantId, g.SavingsAccountId, g.CustomerId, g.BranchId, g.GiftType,
                g.SaleId, g.OccasionName, g.ProductId, g.ProductVariantId, g.ItemDescription,
                g.Quantity, g.EstimatedValue, g.StockDeducted, g.Notes, g.GivenDate,
                g.RecordedByUserId, g.DeviceId, g.OperationId, g.CreatedAt
            ))
            .ToArrayAsync(ct);

        var financialAccounts = await _db.Set<FinancialAccount>().IgnoreQueryFilters()
            .Where(a => a.TenantId == tenantId)
            .AsNoTracking()
            .OrderBy(a => a.CreatedAt)
            .ThenBy(a => a.Id)
            .Select(a => new BackupFinancialAccountDto(
                a.Id, a.TenantId, a.Code, a.Name, a.AccountType, a.BranchId, a.OwnerUserId,
                a.BankName, a.AccountNumberLast4, a.UpiVpa, a.IsSystem, a.IsActive,
                a.CreatedByUserId, a.DeviceId, a.CreatedAt, a.UpdatedAt))
            .ToArrayAsync(ct);

        var internalTransfers = await _db.Set<InternalTransfer>().IgnoreQueryFilters()
            .Where(t => t.TenantId == tenantId)
            .AsNoTracking()
            .OrderBy(t => t.CreatedAt)
            .ThenBy(t => t.Id)
            .Select(t => new BackupInternalTransferDto(
                t.Id, t.TenantId, t.TransferNumber, t.FromAccountId, t.FromBranchId,
                t.ToAccountId, t.ToBranchId, t.Amount, t.TransferDate, t.Reference,
                t.Notes, t.ReversalOfTransferId, t.ReversalReason, t.RecordedByUserId,
                t.DeviceId, t.OperationId, t.IdempotencyKey, t.CreatedAt))
            .ToArrayAsync(ct);

        var financialAccountLedgerEntries = await _db.Set<FinancialAccountLedgerEntry>().IgnoreQueryFilters()
            .Where(e => e.TenantId == tenantId)
            .AsNoTracking()
            .OrderBy(e => e.Id)
            .Select(e => new BackupFinancialAccountLedgerEntryDto(
                e.Id, e.TenantId, e.AccountId, e.BranchId, e.EntryType, e.Debit, e.Credit,
                e.EntryDate, e.TransferId, e.RefType, e.RefId, e.Notes, e.RecordedByUserId,
                e.DeviceId, e.OperationId, e.CreatedAt))
            .ToArrayAsync(ct);

        var dailyCashSessions = await _db.Set<DailyCashSession>().IgnoreQueryFilters()
            .Where(s => s.TenantId == tenantId)
            .AsNoTracking()
            .OrderBy(s => s.BusinessDate)
            .ThenBy(s => s.BranchId)
            .Select(s => new BackupDailyCashSessionDto(
                s.Id, s.TenantId, s.BranchId, s.BusinessDate, s.Status, s.OpeningCash,
                s.OpeningNotes, s.OpenedByUserId, s.OpenedByDeviceId, s.OpenedAt,
                s.ExpectedClosingCash, s.CountedClosingCash, s.DiscrepancyAmount, s.DiscrepancyReason,
                s.SubmittedByUserId, s.SubmittedByDeviceId, s.SubmittedAt,
                s.ApprovedByUserId, s.ApprovedByDeviceId, s.ApprovedAt, s.ApprovalNotes,
                s.ClosedAt, s.ReopenCount, s.LastReopenedByUserId, s.LastReopenedByDeviceId,
                s.LastReopenedAt, s.LastReopenReason))
            .ToArrayAsync(ct);

        var dailyCashSessionEvents = await _db.Set<DailyCashSessionEvent>().IgnoreQueryFilters()
            .Where(e => e.TenantId == tenantId)
            .AsNoTracking()
            .OrderBy(e => e.Id)
            .Select(e => new BackupDailyCashSessionEventDto(
                e.Id, e.TenantId, e.SessionId, e.BranchId, e.BusinessDate, e.EventType,
                e.OpeningCash, e.ExpectedClosingCash, e.CountedClosingCash, e.DiscrepancyAmount,
                e.Reason, e.ActorUserId, e.DeviceId, e.OperationId, e.CreatedAt))
            .ToArrayAsync(ct);

        var openingBalanceSessions = await _db.Set<OpeningBalanceMigrationSession>().IgnoreQueryFilters()
            .Where(s => s.TenantId == tenantId)
            .AsNoTracking()
            .OrderBy(s => s.CreatedAt)
            .Select(s => new BackupOpeningBalanceSessionDto(
                s.Id, s.TenantId, s.AsOfDate, s.Status, s.ControlTotalsJson,
                s.SignedOffByUserId, s.SignedOffByDeviceId, s.SignedOffAt, s.SignOffNotes,
                s.CreatedByUserId, s.CreatedAt, s.UpdatedAt))
            .ToArrayAsync(ct);

        var openingBalanceBatches = await _db.Set<OpeningBalanceBatch>().IgnoreQueryFilters()
            .Where(b => b.TenantId == tenantId)
            .AsNoTracking()
            .OrderBy(b => b.CreatedAt)
            .Select(b => new BackupOpeningBalanceBatchDto(
                b.Id, b.TenantId, b.SessionId, b.BatchNumber, b.Category, b.SourceFormat, b.FileName,
                b.Status, b.AsOfDate, b.PayloadHash, b.TotalRows, b.ValidRows, b.InvalidRows, b.DuplicateRows,
                b.TotalAmount, b.SubmittedByUserId, b.SubmittedByDeviceId, b.OperationId,
                b.PostedByUserId, b.PostedByDeviceId, b.PostedAt, b.CreatedAt, b.UpdatedAt))
            .ToArrayAsync(ct);

        var openingBalanceStagedLines = await _db.Set<OpeningBalanceStagedLine>().IgnoreQueryFilters()
            .Where(l => l.TenantId == tenantId)
            .AsNoTracking()
            .OrderBy(l => l.BatchId)
            .ThenBy(l => l.LineNumber)
            .Select(l => new BackupOpeningBalanceStagedLineDto(
                l.Id, l.TenantId, l.BatchId, l.LineNumber, l.ExternalRef, l.EntityKey,
                l.Amount, l.Quantity, l.UnitCost, l.NormalizedDataJson, l.IsValid, l.IsDuplicate,
                l.ValidationErrorsJson, l.PostedRefType, l.PostedRefId, l.CreatedAt))
            .ToArrayAsync(ct);

        var openingBalanceJournalEntries = await _db.Set<OpeningBalanceJournalEntry>().IgnoreQueryFilters()
            .Where(e => e.TenantId == tenantId)
            .AsNoTracking()
            .OrderBy(e => e.Id)
            .Select(e => new BackupOpeningBalanceJournalEntryDto(
                e.Id, e.TenantId, e.SessionId, e.BatchId, e.Category, e.AccountCode, e.AccountName,
                e.AccountSide, e.Debit, e.Credit, e.EntryDate, e.SubLedgerType, e.SubLedgerRefId,
                e.EntityId, e.BranchId, e.Notes, e.RecordedByUserId, e.DeviceId, e.OperationId, e.CreatedAt))
            .ToArrayAsync(ct);

        var inventoryCostPools = await _db.Set<InventoryCostPool>().IgnoreQueryFilters()
            .Where(p => p.TenantId == tenantId)
            .AsNoTracking()
            .OrderBy(p => p.ProductId)
            .ThenBy(p => p.ProductVariantId)
            .Select(p => new BackupInventoryCostPoolDto(
                p.Id, p.TenantId, p.ProductId, p.ProductVariantId,
                p.TotalQty, p.AverageUnitCost, p.LastRecognizedUnitCost, p.UpdatedAt))
            .ToArrayAsync(ct);

        var inventoryCostHistories = await _db.Set<InventoryCostHistory>().IgnoreQueryFilters()
            .Where(h => h.TenantId == tenantId)
            .AsNoTracking()
            .OrderBy(h => h.CreatedAt)
            .Select(h => new BackupInventoryCostHistoryDto(
                h.Id, h.TenantId, h.BranchId, h.ProductId, h.ProductVariantId, h.PurchaseId,
                h.PreviousAvgCost, h.NewAvgCost, h.PreviousTotalQty, h.AddedQty, h.NewTotalQty,
                h.BasePurchaseRate, h.Freight, h.PurchaseDiscount, h.NonCreditableTax,
                h.OtherAdjustments, h.TotalLandedCost, h.RecognizedUnitCost,
                h.CreatedAt, h.CreatedBy, h.DeviceId, h.OperationId))
            .ToArrayAsync(ct);

        var creditNotes = await _db.Set<CreditNote>().IgnoreQueryFilters()
            .Where(cn => cn.TenantId == tenantId)
            .AsNoTracking()
            .OrderBy(cn => cn.CreatedAt)
            .Select(cn => new BackupCreditNoteDto(
                cn.Id, cn.TenantId, cn.BranchId, cn.CreditNoteNumber, cn.CreditNoteDate,
                cn.OriginalSaleId, cn.OriginalInvoiceNumber, cn.SaleExchangeId, cn.CustomerId,
                cn.CustomerName, cn.CustomerGstin, cn.PlaceOfSupplyStateCode, cn.IsInterState,
                cn.IsNoBillReturn, cn.NoBillApprovalRequestId, cn.EvidenceNotes, cn.Reason,
                cn.TotalTaxable, cn.TotalCgst, cn.TotalSgst, cn.TotalIgst, cn.GrandTotal,
                cn.CreatedBy, cn.CreatedAt, cn.DeviceId, cn.OperationId))
            .ToArrayAsync(ct);

        var creditNoteItems = await _db.Set<CreditNoteItem>().IgnoreQueryFilters()
            .Where(i => i.TenantId == tenantId)
            .AsNoTracking()
            .Select(i => new BackupCreditNoteItemDto(
                i.Id, i.TenantId, i.CreditNoteId, i.OriginalSaleItemId, i.ProductId,
                i.ProductVariantId, i.ItemName, i.Category, i.HsnSnapshot, i.GstRate,
                i.Qty, i.UnitPrice, i.Taxable, i.Cgst, i.Sgst, i.Igst, i.LineTotal,
                i.IsDamaged, i.Imei))
            .ToArrayAsync(ct);

        var debitNotes = await _db.Set<DebitNote>().IgnoreQueryFilters()
            .Where(dn => dn.TenantId == tenantId)
            .AsNoTracking()
            .OrderBy(dn => dn.CreatedAt)
            .Select(dn => new BackupDebitNoteDto(
                dn.Id, dn.TenantId, dn.BranchId, dn.DebitNoteNumber, dn.DebitNoteDate,
                dn.SupplierReturnId, dn.PurchaseId, dn.SupplierInvoiceNumber, dn.SupplierId,
                dn.SupplierName, dn.SupplierGstin, dn.SupplierPhone, dn.SupplierAddress,
                dn.PlaceOfSupplyStateCode, dn.IsInterState, dn.SettlementType, dn.Reason,
                dn.Notes, dn.TotalQty, dn.TotalTaxable, dn.TotalCgst, dn.TotalSgst,
                dn.TotalIgst, dn.GrandTotal, dn.CreatedBy, dn.CreatedAt, dn.DeviceId, dn.OperationId))
            .ToArrayAsync(ct);

        var debitNoteItems = await _db.Set<DebitNoteItem>().IgnoreQueryFilters()
            .Where(i => i.TenantId == tenantId)
            .AsNoTracking()
            .Select(i => new BackupDebitNoteItemDto(
                i.Id, i.TenantId, i.DebitNoteId, i.SupplierReturnItemId, i.ProductId,
                i.ItemName, i.HsnSnapshot, i.GstRate, i.Qty, i.ReturnRate, i.Taxable,
                i.Cgst, i.Sgst, i.Igst, i.LineTotal, i.ImeiNumbers))
            .ToArrayAsync(ct);

        var deliveryChallans = await _db.Set<DeliveryChallan>().IgnoreQueryFilters()
            .Where(dc => dc.TenantId == tenantId)
            .AsNoTracking()
            .OrderBy(dc => dc.CreatedAt)
            .Select(dc => new BackupDeliveryChallanDto(
                dc.Id, dc.TenantId, dc.BranchId, dc.ChallanNumber, dc.ChallanDate,
                dc.ChallanType, dc.CustomerId, dc.RecipientName, dc.RecipientGstin,
                dc.RecipientAddress, dc.PlaceOfSupplyStateCode, dc.VehicleNumber,
                dc.TransporterName, dc.Notes, dc.TotalQty, dc.DeclaredValue, dc.Status,
                dc.ConvertedSaleId, dc.CreatedBy, dc.CreatedAt, dc.DeviceId, dc.OperationId))
            .ToArrayAsync(ct);

        var deliveryChallanItems = await _db.Set<DeliveryChallanItem>().IgnoreQueryFilters()
            .Where(i => i.TenantId == tenantId)
            .AsNoTracking()
            .Select(i => new BackupDeliveryChallanItemDto(
                i.Id, i.TenantId, i.DeliveryChallanId, i.ProductId, i.ProductVariantId,
                i.ItemName, i.HsnSnapshot, i.Qty, i.UnitValue, i.LineTotal, i.Imei))
            .ToArrayAsync(ct);

        var paymentReceipts = await _db.Set<PaymentReceipt>().IgnoreQueryFilters()
            .Where(pr => pr.TenantId == tenantId)
            .AsNoTracking()
            .OrderBy(pr => pr.CreatedAt)
            .Select(pr => new BackupPaymentReceiptDto(
                pr.Id, pr.TenantId, pr.BranchId, pr.ReceiptNumber, pr.ReceiptDate,
                pr.CustomerPaymentId, pr.CustomerAccountPaymentId, pr.SaleId, pr.InvoiceNumber,
                pr.CustomerId, pr.CustomerName, pr.PaymentMode, pr.Amount, pr.Notes,
                pr.CreatedBy, pr.CreatedAt, pr.DeviceId, pr.OperationId))
            .ToArrayAsync(ct);

        var invoiceNumberRanges = await _db.Set<InvoiceNumberRange>().IgnoreQueryFilters()
            .Where(r => r.TenantId == tenantId)
            .AsNoTracking()
            .OrderBy(r => r.AllocatedAt)
            .ThenBy(r => r.Id)
            .Select(r => new BackupInvoiceNumberRangeDto(
                r.Id, r.TenantId, r.BranchId, r.DeviceId, r.SeriesKey, r.BranchCode,
                r.FinancialYearLabel, r.RangeStart, r.RangeEnd, r.NextSeq, r.Status,
                r.AllocatedByUserId, r.AllocatedAt, r.UpdatedAt))
            .ToArrayAsync(ct);

        var paymentVerifications = await _db.Set<PaymentVerification>().IgnoreQueryFilters()
            .Where(v => v.TenantId == tenantId)
            .AsNoTracking()
            .OrderBy(v => v.RecordedAt)
            .ThenBy(v => v.Id)
            .Select(v => new BackupPaymentVerificationDto(
                v.Id, v.TenantId, v.BranchId, v.CustomerPaymentId, v.SaleId, v.PaymentMode,
                v.Amount, v.ClearingAccountId, v.SettlementAccountId, v.PaymentReference,
                v.MaskedPayerDetails, v.Status, v.DeviceId, v.OperationId, v.RecordedByUserId,
                v.RecordedAt, v.VerificationEvidence, v.VerifiedAmount, v.MismatchReason,
                v.VerifiedByUserId, v.VerifiedAt, v.SettlementTransferId, v.ExceptionApprovalRequestId))
            .ToArrayAsync(ct);

        var saleExchanges = await _db.Set<SaleExchange>().IgnoreQueryFilters()
            .Where(ex => ex.TenantId == tenantId)
            .AsNoTracking()
            .OrderBy(ex => ex.CreatedAt)
            .ThenBy(ex => ex.Id)
            .Select(ex => new BackupSaleExchangeDto(
                ex.Id, ex.TenantId, ex.BranchId, ex.OriginalSaleId, ex.ReplacementSaleId, ex.ReturnBranchId,
                ex.ReturnAmount, ex.ReplacementAmount, ex.NetDifference, ex.Direction,
                ex.SettlementAmount, ex.SettlementPaymentMode, ex.Reason, ex.CreatedBy, ex.CreatedAt,
                ex.DeviceId, ex.OperationId))
            .ToArrayAsync(ct);

        var saleExchangeItems = await _db.Set<SaleExchangeItem>().IgnoreQueryFilters()
            .Where(i => i.TenantId == tenantId)
            .AsNoTracking()
            .OrderBy(i => i.SaleExchangeId)
            .ThenBy(i => i.Id)
            .Select(i => new BackupSaleExchangeItemDto(
                i.Id, i.TenantId, i.SaleExchangeId, i.OriginalSaleItemId, i.ProductId,
                i.Qty, i.ReturnAmount, i.IsDamaged))
            .ToArrayAsync(ct);

        var exportedAt = _clock.UtcNow;
        var dto = new TenantBackupDto(
            "2.0",
            exportedAt,
            tenantId,
            tenantDto ?? (object)new { },
            branches.Cast<object>().ToArray(),
            settings.Cast<object>().ToArray(),
            users.Cast<object>().ToArray(),
            roles.Cast<object>().ToArray(),
            rolePermissions.Cast<object>().ToArray(),
            userBranches.Cast<object>().ToArray(),
            userRoleAssignments.Cast<object>().ToArray(),
            products.Cast<object>().ToArray(),
            branchInventories.Cast<object>().ToArray(),
            purchases.Cast<object>().ToArray(),
            inventoryImeis.Cast<object>().ToArray(),
            inventoryMovements.Cast<object>().ToArray(),
            sales.Cast<object>().ToArray(),
            saleItems.Cast<object>().ToArray(),
            customerPayments.Cast<object>().ToArray(),
            customers.Cast<object>().ToArray(),
            customerLedgerEntries.Cast<object>().ToArray(),
            suppliers.Cast<object>().ToArray(),
            supplierTransactions.Cast<object>().ToArray(),
            supplierLedgerEntries.Cast<object>().ToArray(),
            supplierReturns.Cast<object>().ToArray(),
            supplierReturnItems.Cast<object>().ToArray(),
            expenses.Cast<object>().ToArray(),
            liabilities.Cast<object>().ToArray(),
            liabilityPayments.Cast<object>().ToArray(),
            locationTypes.Cast<object>().ToArray(),
            approvalRequests.Cast<object>().ToArray(),
            invoiceSequences.Cast<object>().ToArray(),
            inventoryTransfers.Cast<object>().ToArray(),
            importBatches.Cast<object>().ToArray(),
            devices.Cast<object>().ToArray(),
            clientDiagnosticReports.Cast<object>().ToArray(),
            idempotencyKeys.Cast<object>().ToArray(),
            encryptionKeys.Cast<object>().ToArray(),
            warrantyRegistrations.Cast<object>().ToArray(),
            inventoryTransferReceipts.Cast<object>().ToArray(),
            inventoryTransferDiscrepancies.Cast<object>().ToArray(),
            stockCountSessions.Cast<object>().ToArray(),
            stockCountLines.Cast<object>().ToArray(),
            pendingStockDiscrepancies.Cast<object>().ToArray(),
            productVariants.Cast<object>().ToArray(),
            customerAccountPayments.Cast<object>().ToArray(),
            customerPaymentAllocations.Cast<object>().ToArray(),
            customerPaymentAllocationReversals.Cast<object>().ToArray(),
            paymentReminders.Cast<object>().ToArray(),
            documentAttachments.Cast<object>().ToArray(),
            expenseCategories.Cast<object>().ToArray(),
            approvalThresholds.Cast<object>().ToArray(),
            wasooliAssignments.Cast<object>().ToArray(),
            wasooliCollections.Cast<object>().ToArray(),
            wasooliDeposits.Cast<object>().ToArray(),
            workerCashLedgerEntries.Cast<object>().ToArray(),
            employeeAdvances.Cast<object>().ToArray(),
            employeeAdvanceLedgerEntries.Cast<object>().ToArray(),
            customerSavingsAccounts.Cast<object>().ToArray(),
            customerSavingsLedgerEntries.Cast<object>().ToArray(),
            customerSavingsGifts.Cast<object>().ToArray(),
            financialAccounts.Cast<object>().ToArray(),
            internalTransfers.Cast<object>().ToArray(),
            financialAccountLedgerEntries.Cast<object>().ToArray(),
            dailyCashSessions.Cast<object>().ToArray(),
            dailyCashSessionEvents.Cast<object>().ToArray(),
            openingBalanceSessions.Cast<object>().ToArray(),
            openingBalanceBatches.Cast<object>().ToArray(),
            openingBalanceStagedLines.Cast<object>().ToArray(),
            openingBalanceJournalEntries.Cast<object>().ToArray(),
            inventoryCostPools.Cast<object>().ToArray(),
            inventoryCostHistories.Cast<object>().ToArray(),
            creditNotes.Cast<object>().ToArray(),
            creditNoteItems.Cast<object>().ToArray(),
            debitNotes.Cast<object>().ToArray(),
            debitNoteItems.Cast<object>().ToArray(),
            deliveryChallans.Cast<object>().ToArray(),
            deliveryChallanItems.Cast<object>().ToArray(),
            paymentReceipts.Cast<object>().ToArray(),
            purchaseInvoices.Cast<object>().ToArray(),
            invoiceNumberRanges.Cast<object>().ToArray(),
            paymentVerifications.Cast<object>().ToArray(),
            customerUdhaari.Cast<object>().ToArray(),
            customerUdhaariReversals.Cast<object>().ToArray(),
            purchaseExtractionDrafts.Cast<object>().ToArray(),
            productCategories.Cast<object>().ToArray(),
            categoryAttributes.Cast<object>().ToArray(),
            productBarcodes.Cast<object>().ToArray(),
            saleExchanges.Cast<object>().ToArray(),
            saleExchangeItems.Cast<object>().ToArray()
        );

        if (request.UploadPlaintextToStorage)
        {
            var jsonBytes = JsonSerializer.SerializeToUtf8Bytes(dto, new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                WriteIndented = false
            });

            var timestamp = exportedAt.ToString("yyyyMMddHHmmss");
            var key = $"{tenantId}/backup-{timestamp}.json";
            var backupsBucket = string.IsNullOrWhiteSpace(_storageOptions.BackupsBucket)
                ? "muhaasib-backups"
                : _storageOptions.BackupsBucket;

            await _objectStorage.UploadAsync(backupsBucket, key, jsonBytes, "application/json", ct);
        }

        return dto;
    }
}
