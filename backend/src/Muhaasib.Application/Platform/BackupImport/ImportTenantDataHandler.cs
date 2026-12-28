using System.Text.Json;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Customers;
using Muhaasib.Application.Platform.BackupExport;
using Muhaasib.Application.Security;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Documents;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;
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

namespace Muhaasib.Application.Platform.BackupImport;

public class ImportTenantDataHandler : IRequestHandler<ImportTenantDataCommand, ImportResultDto>
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock? _clock;
    private readonly IMemoryCache? _cache;
    private readonly DeviceStatusCacheCoordinator? _deviceCoordinator;
    private readonly TransactionPostCommitContext? _postCommit;
    private readonly IObjectStorageService? _objectStorage;

    public ImportTenantDataHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBusinessClock? clock = null,
        IMemoryCache? cache = null,
        DeviceStatusCacheCoordinator? deviceCoordinator = null,
        TransactionPostCommitContext? postCommit = null,
        IObjectStorageService? objectStorage = null)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
        _cache = cache;
        _deviceCoordinator = deviceCoordinator;
        _postCommit = postCommit;
        _objectStorage = objectStorage;
    }

    public async Task<ImportResultDto> Handle(ImportTenantDataCommand request, CancellationToken ct)
    {
        // 1. Structural & invariant validation before touching database
        if (request.Backup == null || (request.Backup.SchemaVersion != "1.0" && request.Backup.SchemaVersion != "2.0"))
        {
            return new ImportResultDto(false, new(), "unsupported_schema_version: Backup schema version must be 1.0 or 2.0");
        }

        var isLegacySchema = request.Backup.SchemaVersion == "1.0";
        var tenantId = _scope.TenantId;
        if (request.Backup.TenantId != tenantId)
        {
            return new ImportResultDto(false, new(), "cross_tenant_restore_not_allowed: Backup belongs to a different tenant.");
        }

        var approvalDtos = DeserializeTable<BackupApprovalRequestDto>(request.Backup.ApprovalRequests);
        var approvalEntities = new List<ApprovalRequest>(approvalDtos.Count);
        foreach (var ar in approvalDtos)
        {
            try
            {
                approvalEntities.Add(ApprovalRequest.Rehydrate(
                    ar.Id, ar.TenantId, ar.BranchId, ar.OperationType, ar.EntityType, ar.EntityId,
                    ar.RequesterUserId, ar.RequesterDeviceId, ar.RequestedAt, ar.RequestedValue, ar.BaselineValue,
                    ar.RequestReason, ar.MetadataJson, ar.Decision, ar.ApproverUserId, ar.ApproverDeviceId,
                    ar.DecidedAt, ar.DecisionComment));
            }
            catch (DomainValidationException ex)
            {
                return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
            }
        }

        if (!TryDeserializeTable<BackupApprovalThresholdDto>(
                request.Backup.ApprovalThresholds,
                out var approvalThresholdDtos,
                out var approvalThresholdParseError,
                errorCode: "invalid_approval_threshold",
                tableLabel: "Backup approval thresholds"))
        {
            return new ImportResultDto(false, new(), approvalThresholdParseError);
        }
        var approvalThresholdEntities = new List<ApprovalThreshold>(approvalThresholdDtos.Count);
        var seenThresholdScopes = new HashSet<(string OperationType, Guid? WorkerUserId)>();
        foreach (var at in approvalThresholdDtos)
        {
            if (at.TenantId != tenantId)
            {
                return new ImportResultDto(false, new(), "cross_tenant_restore_not_allowed: Backup contains rows belonging to a different tenant.");
            }
            try
            {
                var entity = ApprovalThreshold.Rehydrate(
                    at.Id, at.TenantId, at.OperationType, at.WorkerUserId, at.ThresholdAmount, at.UpdatedByUserId, at.UpdatedAt);
                if (!seenThresholdScopes.Add((entity.OperationType, entity.WorkerUserId)))
                {
                    return new ImportResultDto(false, new(), "invalid_approval_threshold: Backup contains duplicate approval threshold entries for the same scope.");
                }
                approvalThresholdEntities.Add(entity);
            }
            catch (Exception ex) when (ex is DomainValidationException or ArgumentException)
            {
                var code = ex is DomainValidationException dve ? dve.Code : "invalid_approval_threshold";
                return new ImportResultDto(false, new(), $"{code}: {ex.Message}");
            }
        }

        var deviceDtos = DeserializeTable<BackupDeviceDto>(request.Backup.Devices);
        var deviceEntities = new List<Device>(deviceDtos.Count);
        foreach (var dev in deviceDtos)
        {
            try
            {
                deviceEntities.Add(Device.Rehydrate(
                    dev.Id, dev.TenantId, dev.DeviceId, dev.FriendlyName, dev.Platform, dev.Status,
                    dev.RequestedByUserId, dev.EnrolledAt, dev.ApprovedByUserId, dev.ApprovedAt,
                    dev.RevokedByUserId, dev.RevokedAt, dev.RevocationReason));
            }
            catch (DomainValidationException ex)
            {
                return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
            }
        }

        var encryptionKeyDtos = DeserializeTable<BackupTenantEncryptionKeyDto>(request.Backup.TenantEncryptionKeys);
        var encryptionKeyEntities = new List<TenantEncryptionKey>(encryptionKeyDtos.Count);
        foreach (var ek in encryptionKeyDtos)
        {
            if (ek.TenantId != tenantId)
            {
                return new ImportResultDto(false, new(), "cross_tenant_restore_not_allowed: Backup contains rows belonging to a different tenant.");
            }
            try
            {
                var entity = TenantEncryptionKey.Rehydrate(
                    ek.Id, tenantId, ek.KeyVersion, ek.Algorithm, ek.Status, ek.MasterKeyId,
                    ek.KeyFingerprint, ek.ServerWrappedKey, ek.RecoveryWrappedKey, ek.RecoveryKdfSalt, ek.RecoveryKdfParams,
                    ek.CreatedByUserId, ek.CreatedByDeviceId, ek.CreatedAt,
                    ek.RotatedByUserId, ek.RotatedAt, ek.RevokedByUserId, ek.RevokedAt, ek.RevocationReason);
                if (entity.HasRecoveryWrapping
                    && !RecoveryKdfProfileValidator.TryParse(entity.RecoveryKdfSalt, entity.RecoveryKdfParams, out _, out _))
                {
                    return new ImportResultDto(false, new(), "invalid_encryption_key_record: Recovery KDF parameters are invalid or exceed supported bounds.");
                }
                encryptionKeyEntities.Add(entity);
            }
            catch (DomainValidationException ex)
            {
                return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
            }
        }
        if (encryptionKeyEntities.Count(k => k.Status == EncryptionKeyStatus.Active) > 1)
        {
            return new ImportResultDto(false, new(), "invalid_encryption_key_record: Backup cannot contain more than one Active encryption key.");
        }
        if (encryptionKeyEntities.GroupBy(k => k.KeyVersion).Any(g => g.Count() > 1))
        {
            return new ImportResultDto(false, new(), "invalid_encryption_key_record: Backup cannot contain duplicate encryption key versions.");
        }

        if (!TryDeserializeTable<BackupDocumentAttachmentDto>(
                request.Backup.DocumentAttachments,
                out var documentAttachmentDtos,
                out var docParseError,
                "invalid_attachment_record",
                "Backup document attachments"))
        {
            return new ImportResultDto(false, new(), docParseError);
        }

        var documentAttachmentEntities = new List<DocumentAttachment>(documentAttachmentDtos.Count);
        foreach (var doc in documentAttachmentDtos)
        {
            if (doc.TenantId != tenantId)
            {
                return new ImportResultDto(false, new(), "cross_tenant_restore_not_allowed: Backup contains document attachments belonging to a different tenant.");
            }
            try
            {
                documentAttachmentEntities.Add(DocumentAttachment.Rehydrate(
                    doc.Id, tenantId, doc.BranchId, doc.OwnerType, doc.OwnerId, doc.DocumentKind,
                    doc.OriginalFileName, doc.ContentType, doc.SizeBytes, doc.PlaintextSha256,
                    doc.StorageBucket, doc.StorageKey, doc.StorageSha256,
                    doc.IsEncrypted, doc.EncryptionKeyVersion, doc.EncryptionEnvelopeVersion,
                    doc.UploadedByUserId, doc.UploadedByDeviceId, doc.OperationId, doc.UploadedAt,
                    doc.Status, doc.RemovedByUserId, doc.RemovedByDeviceId, doc.RemovedAt,
                    doc.RemovalReason, doc.ReplacedByAttachmentId));
            }
            catch (DomainValidationException ex)
            {
                return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
            }
            catch (ArgumentException ex)
            {
                return new ImportResultDto(false, new(), $"invalid_attachment_record: {ex.Message}");
            }
        }
        var docIdsInBackup = documentAttachmentEntities.Select(d => d.Id).ToHashSet();
        if (docIdsInBackup.Count != documentAttachmentEntities.Count)
        {
            return new ImportResultDto(false, new(), "invalid_attachment_record: Backup contains duplicate document attachment IDs.");
        }
        if (documentAttachmentEntities.Any(d => d.ReplacedByAttachmentId.HasValue && !docIdsInBackup.Contains(d.ReplacedByAttachmentId.Value)))
        {
            return new ImportResultDto(false, new(), "invalid_attachment_record: Backup contains a document attachment referencing a missing replacement.");
        }
        if (documentAttachmentEntities
                .GroupBy(d => (d.StorageBucket, d.StorageKey))
                .Any(g => g.Count() > 1))
        {
            return new ImportResultDto(false, new(), "invalid_attachment_record: Backup contains duplicate document storage keys.");
        }
        var orderedDocumentAttachments = new List<DocumentAttachment>(documentAttachmentEntities.Count);
        if (documentAttachmentEntities.Count > 0)
        {
            var remaining = documentAttachmentEntities.ToList();
            var inserted = new HashSet<Guid>();
            while (remaining.Count > 0)
            {
                var ready = remaining
                    .Where(d => !d.ReplacedByAttachmentId.HasValue || inserted.Contains(d.ReplacedByAttachmentId.Value))
                    .ToList();
                if (ready.Count == 0)
                {
                    return new ImportResultDto(false, new(), "invalid_attachment_record: Backup contains a cycle in document attachment replacement links.");
                }
                foreach (var item in ready)
                {
                    orderedDocumentAttachments.Add(item);
                    inserted.Add(item.Id);
                    remaining.Remove(item);
                }
            }
        }

        var diagDtos = DeserializeTable<BackupClientDiagnosticReportDto>(request.Backup.ClientDiagnosticReports);
        var diagEntities = new List<ClientDiagnosticReport>(diagDtos.Count);
        foreach (var dr in diagDtos)
        {
            if (dr.TenantId != tenantId)
            {
                return new ImportResultDto(false, new(), "cross_tenant_restore_not_allowed: Backup contains rows belonging to a different tenant.");
            }
            try
            {
                diagEntities.Add(ClientDiagnosticReport.Rehydrate(
                    dr.Id, tenantId, dr.BranchId, dr.UserId, dr.DeviceId, dr.CorrelationId, dr.OperationId,
                    dr.Severity, dr.Category, dr.Module, dr.Action, dr.AppVersion, dr.ErrorCode,
                    dr.Message, dr.StackTrace, dr.SyncState, dr.RetryCount, dr.MetadataJson,
                    dr.OccurredAt, dr.UploadedAt));
            }
            catch (DomainValidationException ex)
            {
                return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
            }
        }

        var hasExplicitIdempotencyKeys = request.Backup.IdempotencyKeys is not null;
        if (!TryDeserializeTable<BackupIdempotencyKeyDto>(request.Backup.IdempotencyKeys, out var idempotencyKeyDtos, out var idempotencyParseError))
        {
            return new ImportResultDto(false, new(), idempotencyParseError!);
        }

        var rawIdempotencyEntities = new List<IdempotencyRecord>(idempotencyKeyDtos.Count);
        foreach (var ik in idempotencyKeyDtos)
        {
            if (ik.TenantId != tenantId)
            {
                return new ImportResultDto(false, new(), "cross_tenant_restore_not_allowed: Backup contains rows belonging to a different tenant.");
            }
            try
            {
                var entity = IdempotencyRecord.Rehydrate(
                    tenantId, ik.UserId, ik.Key, ik.Endpoint, ik.RequestHash,
                    ik.ResponseStatus, ik.ResponseBodyJson, ik.CreatedAt, ik.OperationId, ik.EffectRef);
                if (!string.Equals(entity.Endpoint, "tenant.import", StringComparison.Ordinal))
                {
                    rawIdempotencyEntities.Add(entity);
                }
            }
            catch (DomainValidationException ex)
            {
                return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
            }
        }

        var tenantDto = DeserializeSingle<BackupTenantDto>(request.Backup.Tenant);
        if (tenantDto != null && tenantDto.Id != tenantId)
        {
            return new ImportResultDto(false, new(), "cross_tenant_restore_not_allowed: Backup tenant metadata does not match the authenticated tenant.");
        }

        var locationTypeDtos = DeserializeTable<BackupLocationTypeDto>(request.Backup.LocationTypes);
        var branchDtos = DeserializeTable<BackupBranchDto>(request.Backup.Branches);
        var settingDtos = DeserializeTable<BackupSettingDto>(request.Backup.Settings);
        var rolePermissionDtos = DeserializeTable<BackupRolePermissionDto>(request.Backup.RolePermissions);
        var roleDtos = DeserializeTable<BackupRoleDto>(request.Backup.Roles);
        var userDtos = DeserializeTable<BackupUserDto>(request.Backup.Users);
        var userBranchDtos = DeserializeTable<BackupUserBranchDto>(request.Backup.UserBranches);
        var userRoleDtos = DeserializeTable<BackupUserRoleAssignmentDto>(request.Backup.UserRoleAssignments);
        var productDtos = DeserializeTable<BackupProductDto>(request.Backup.Products);
        if (!TryDeserializeTable<BackupProductCategoryDto>(
                request.Backup.ProductCategories,
                out var productCategoryDtos,
                out var productCategoryParseError,
                errorCode: "invalid_backup_data",
                tableLabel: "Product category rows"))
        {
            return new ImportResultDto(false, new(), productCategoryParseError);
        }
        if (!TryDeserializeTable<BackupCategoryAttributeDto>(
                request.Backup.CategoryAttributes,
                out var categoryAttributeDtos,
                out var categoryAttributeParseError,
                errorCode: "invalid_backup_data",
                tableLabel: "Category attribute rows"))
        {
            return new ImportResultDto(false, new(), categoryAttributeParseError);
        }
        if (!TryDeserializeTable<BackupProductVariantDto>(request.Backup.ProductVariants, out var productVariantDtos, out var productVariantParseError))
        {
            return new ImportResultDto(false, new(), $"invalid_backup_data: {productVariantParseError}");
        }
        if (!TryDeserializeTable<BackupProductBarcodeDto>(
                request.Backup.ProductBarcodes,
                out var productBarcodeDtos,
                out var productBarcodeParseError,
                errorCode: "invalid_backup_data",
                tableLabel: "Product barcode rows"))
        {
            return new ImportResultDto(false, new(), productBarcodeParseError);
        }
        if (!TryDeserializeTable<BackupSaleExchangeDto>(
                request.Backup.SaleExchanges,
                out var saleExchangeDtos,
                out var saleExchangeParseError,
                errorCode: "invalid_backup_data",
                tableLabel: "Sale exchange rows"))
        {
            return new ImportResultDto(false, new(), saleExchangeParseError);
        }
        if (!TryDeserializeTable<BackupSaleExchangeItemDto>(
                request.Backup.SaleExchangeItems,
                out var saleExchangeItemDtos,
                out var saleExchangeItemParseError,
                errorCode: "invalid_backup_data",
                tableLabel: "Sale exchange item rows"))
        {
            return new ImportResultDto(false, new(), saleExchangeItemParseError);
        }
        var branchInvDtos = DeserializeTable<BackupBranchInventoryDto>(request.Backup.BranchInventories);
        var supplierDtos = DeserializeTable<BackupSupplierDto>(request.Backup.Suppliers);
        var importBatchDtos = DeserializeTable<BackupImportBatchDto>(request.Backup.ImportBatches);
        var purchaseInvoiceDtos = DeserializeTable<BackupPurchaseInvoiceDto>(request.Backup.PurchaseInvoices);
        if (!TryDeserializeTable<BackupPurchaseExtractionDraftDto>(
                request.Backup.PurchaseExtractionDrafts,
                out var purchaseExtractionDraftDtos,
                out var extractionDraftParseError,
                errorCode: "invalid_backup_data",
                tableLabel: "Purchase extraction draft rows"))
        {
            return new ImportResultDto(false, new(), extractionDraftParseError);
        }
        var hasExplicitPurchaseInvoices = request.Backup.PurchaseInvoices is not null;
        var purchaseDtos = DeserializeTable<BackupPurchaseDto>(request.Backup.Purchases);
        var imeiDtos = DeserializeTable<BackupInventoryImeiDto>(request.Backup.InventoryImeis);
        var transferDtos = DeserializeTable<BackupInventoryTransferDto>(request.Backup.InventoryTransfers);
        var transferReceiptDtos = DeserializeTable<BackupInventoryTransferReceiptDto>(request.Backup.InventoryTransferReceipts);
        var transferDiscrepancyDtos = DeserializeTable<BackupInventoryTransferDiscrepancyDto>(request.Backup.InventoryTransferDiscrepancies);
        var stockCountSessionDtos = DeserializeTable<BackupStockCountSessionDto>(request.Backup.StockCountSessions);
        var stockCountLineDtos = DeserializeTable<BackupStockCountLineDto>(request.Backup.StockCountLines);
        var movementDtos = DeserializeTable<BackupInventoryMovementDto>(request.Backup.InventoryMovements);
        if (!TryDeserializeTable<BackupCustomerDto>(
            request.Backup.Customers,
            out var customerDtos,
            out var customerParseError,
            errorCode: "invalid_backup_data",
            tableLabel: "Customer rows"))
        {
            return new ImportResultDto(false, new(), customerParseError);
        }
        var saleDtos = DeserializeTable<BackupSaleDto>(request.Backup.Sales);
        var saleItemDtos = DeserializeTable<BackupSaleItemDto>(request.Backup.SaleItems);
        var warrantyRegDtos = DeserializeTable<BackupWarrantyRegistrationDto>(request.Backup.WarrantyRegistrations);
        var pendingDiscrepancyDtos = DeserializeTable<BackupPendingStockDiscrepancyDto>(request.Backup.PendingStockDiscrepancies);
        var custPaymentDtos = DeserializeTable<BackupCustomerPaymentDto>(request.Backup.CustomerPayments);
        if (!TryDeserializeTable<BackupCustomerAccountPaymentDto>(
            request.Backup.CustomerAccountPayments,
            out var custAccountPaymentDtos,
            out var custAccountPaymentParseError,
            errorCode: "invalid_backup_data",
            tableLabel: "Customer account payment rows"))
        {
            return new ImportResultDto(false, new(), custAccountPaymentParseError);
        }
        if (!TryDeserializeTable<BackupCustomerPaymentAllocationDto>(
            request.Backup.CustomerPaymentAllocations,
            out var custPaymentAllocationDtos,
            out var custPaymentAllocationParseError,
            errorCode: "invalid_backup_data",
            tableLabel: "Customer payment allocation rows"))
        {
            return new ImportResultDto(false, new(), custPaymentAllocationParseError);
        }
        if (!TryDeserializeTable<BackupCustomerPaymentAllocationReversalDto>(
            request.Backup.CustomerPaymentAllocationReversals,
            out var custPaymentAllocationReversalDtos,
            out var custPaymentAllocationReversalParseError,
            errorCode: "invalid_backup_data",
            tableLabel: "Customer payment allocation reversal rows"))
        {
            return new ImportResultDto(false, new(), custPaymentAllocationReversalParseError);
        }
        if (!TryDeserializeTable<BackupPaymentReminderDto>(
            request.Backup.PaymentReminders,
            out var paymentReminderDtos,
            out var paymentReminderParseError,
            errorCode: "invalid_backup_data",
            tableLabel: "Payment reminder rows"))
        {
            return new ImportResultDto(false, new(), paymentReminderParseError);
        }
        if (!TryDeserializeTable<BackupCustomerUdhaariDto>(
            request.Backup.CustomerUdhaari,
            out var customerUdhaariDtos,
            out var customerUdhaariParseError,
            errorCode: "invalid_backup_data",
            tableLabel: "Customer udhaari rows"))
        {
            return new ImportResultDto(false, new(), customerUdhaariParseError);
        }
        if (!TryDeserializeTable<BackupCustomerUdhaariReversalDto>(
            request.Backup.CustomerUdhaariReversals,
            out var customerUdhaariReversalDtos,
            out var customerUdhaariReversalParseError,
            errorCode: "invalid_backup_data",
            tableLabel: "Customer udhaari reversal rows"))
        {
            return new ImportResultDto(false, new(), customerUdhaariReversalParseError);
        }
        if (!TryDeserializeTable<BackupWasooliAssignmentDto>(
            request.Backup.WasooliAssignments,
            out var wasooliAssignmentDtos,
            out var wasooliAssignmentParseError,
            errorCode: "invalid_backup_data",
            tableLabel: "Wasooli assignment rows"))
        {
            return new ImportResultDto(false, new(), wasooliAssignmentParseError);
        }
        if (!TryDeserializeTable<BackupWasooliCollectionDto>(
            request.Backup.WasooliCollections,
            out var wasooliCollectionDtos,
            out var wasooliCollectionParseError,
            errorCode: "invalid_backup_data",
            tableLabel: "Wasooli collection rows"))
        {
            return new ImportResultDto(false, new(), wasooliCollectionParseError);
        }
        if (!TryDeserializeTable<BackupWasooliDepositDto>(
            request.Backup.WasooliDeposits,
            out var wasooliDepositDtos,
            out var wasooliDepositParseError,
            errorCode: "invalid_backup_data",
            tableLabel: "Wasooli deposit rows"))
        {
            return new ImportResultDto(false, new(), wasooliDepositParseError);
        }
        if (!TryDeserializeTable<BackupWorkerCashLedgerEntryDto>(
            request.Backup.WorkerCashLedgerEntries,
            out var workerCashLedgerDtos,
            out var workerCashLedgerParseError,
            errorCode: "invalid_backup_data",
            tableLabel: "Worker cash ledger rows"))
        {
            return new ImportResultDto(false, new(), workerCashLedgerParseError);
        }
        if (!TryDeserializeTable<BackupEmployeeAdvanceDto>(
            request.Backup.EmployeeAdvances,
            out var employeeAdvanceDtos,
            out var employeeAdvanceParseError,
            errorCode: "invalid_backup_data",
            tableLabel: "Employee advance rows"))
        {
            return new ImportResultDto(false, new(), employeeAdvanceParseError);
        }
        if (!TryDeserializeTable<BackupEmployeeAdvanceLedgerEntryDto>(
            request.Backup.EmployeeAdvanceLedgerEntries,
            out var employeeAdvanceLedgerDtos,
            out var employeeAdvanceLedgerParseError,
            errorCode: "invalid_backup_data",
            tableLabel: "Employee advance ledger rows"))
        {
            return new ImportResultDto(false, new(), employeeAdvanceLedgerParseError);
        }
        if (!TryDeserializeTable<BackupCustomerSavingsAccountDto>(
            request.Backup.CustomerSavingsAccounts,
            out var savingsAccountDtos,
            out var savingsAccountParseError,
            errorCode: "invalid_backup_data",
            tableLabel: "Customer savings account rows"))
        {
            return new ImportResultDto(false, new(), savingsAccountParseError);
        }
        if (!TryDeserializeTable<BackupCustomerSavingsLedgerEntryDto>(
            request.Backup.CustomerSavingsLedgerEntries,
            out var savingsLedgerDtos,
            out var savingsLedgerParseError,
            errorCode: "invalid_backup_data",
            tableLabel: "Customer savings ledger rows"))
        {
            return new ImportResultDto(false, new(), savingsLedgerParseError);
        }
        if (!TryDeserializeTable<BackupCustomerSavingsGiftDto>(
            request.Backup.CustomerSavingsGifts,
            out var savingsGiftDtos,
            out var savingsGiftParseError,
            errorCode: "invalid_backup_data",
            tableLabel: "Customer savings gift rows"))
        {
            return new ImportResultDto(false, new(), savingsGiftParseError);
        }
        if (!TryDeserializeTable<BackupFinancialAccountDto>(
            request.Backup.FinancialAccounts,
            out var financialAccountDtos,
            out var financialAccountParseError,
            errorCode: "invalid_backup_data",
            tableLabel: "Financial account rows"))
        {
            return new ImportResultDto(false, new(), financialAccountParseError);
        }
        if (!TryDeserializeTable<BackupInternalTransferDto>(
            request.Backup.InternalTransfers,
            out var internalTransferDtos,
            out var internalTransferParseError,
            errorCode: "invalid_backup_data",
            tableLabel: "Internal transfer rows"))
        {
            return new ImportResultDto(false, new(), internalTransferParseError);
        }
        if (!TryDeserializeTable<BackupFinancialAccountLedgerEntryDto>(
            request.Backup.FinancialAccountLedgerEntries,
            out var financialAccountLedgerDtos,
            out var financialAccountLedgerParseError,
            errorCode: "invalid_backup_data",
            tableLabel: "Financial account ledger rows"))
        {
            return new ImportResultDto(false, new(), financialAccountLedgerParseError);
        }
        if (!TryDeserializeTable<BackupDailyCashSessionDto>(
            request.Backup.DailyCashSessions,
            out var dailyCashSessionDtos,
            out var dailyCashSessionParseError,
            errorCode: "invalid_backup_data",
            tableLabel: "Daily cash session rows"))
        {
            return new ImportResultDto(false, new(), dailyCashSessionParseError);
        }
        if (!TryDeserializeTable<BackupDailyCashSessionEventDto>(
            request.Backup.DailyCashSessionEvents,
            out var dailyCashSessionEventDtos,
            out var dailyCashSessionEventParseError,
            errorCode: "invalid_backup_data",
            tableLabel: "Daily cash session event rows"))
        {
            return new ImportResultDto(false, new(), dailyCashSessionEventParseError);
        }
        if (!TryDeserializeTable<BackupOpeningBalanceSessionDto>(
            request.Backup.OpeningBalanceSessions,
            out var obSessionDtos,
            out var obSessionParseError,
            errorCode: "invalid_backup_data",
            tableLabel: "Opening balance session rows"))
        {
            return new ImportResultDto(false, new(), obSessionParseError);
        }
        if (!TryDeserializeTable<BackupOpeningBalanceBatchDto>(
            request.Backup.OpeningBalanceBatches,
            out var obBatchDtos,
            out var obBatchParseError,
            errorCode: "invalid_backup_data",
            tableLabel: "Opening balance batch rows"))
        {
            return new ImportResultDto(false, new(), obBatchParseError);
        }
        if (!TryDeserializeTable<BackupOpeningBalanceStagedLineDto>(
            request.Backup.OpeningBalanceStagedLines,
            out var obLineDtos,
            out var obLineParseError,
            errorCode: "invalid_backup_data",
            tableLabel: "Opening balance staged line rows"))
        {
            return new ImportResultDto(false, new(), obLineParseError);
        }
        if (!TryDeserializeTable<BackupOpeningBalanceJournalEntryDto>(
            request.Backup.OpeningBalanceJournalEntries,
            out var obJournalDtos,
            out var obJournalParseError,
            errorCode: "invalid_backup_data",
            tableLabel: "Opening balance journal entry rows"))
        {
            return new ImportResultDto(false, new(), obJournalParseError);
        }
        if (!TryDeserializeTable<BackupInventoryCostPoolDto>(
            request.Backup.InventoryCostPools,
            out var costPoolDtos,
            out var costPoolParseError,
            errorCode: "invalid_backup_data",
            tableLabel: "Inventory cost pool rows"))
        {
            return new ImportResultDto(false, new(), costPoolParseError);
        }
        if (!TryDeserializeTable<BackupInventoryCostHistoryDto>(
            request.Backup.InventoryCostHistories,
            out var costHistoryDtos,
            out var costHistoryParseError,
            errorCode: "invalid_backup_data",
            tableLabel: "Inventory cost history rows"))
        {
            return new ImportResultDto(false, new(), costHistoryParseError);
        }
        var custLedgerDtos = DeserializeTable<BackupCustomerLedgerEntryDto>(request.Backup.CustomerLedgerEntries);
        var supplierTxnDtos = DeserializeTable<BackupSupplierTransactionDto>(request.Backup.SupplierTransactions);
        var supplierLedgerDtos = DeserializeTable<BackupSupplierLedgerEntryDto>(request.Backup.SupplierLedgerEntries);
        var supplierReturnDtos = DeserializeTable<BackupSupplierReturnDto>(request.Backup.SupplierReturns);
        var supplierReturnItemDtos = DeserializeTable<BackupSupplierReturnItemDto>(request.Backup.SupplierReturnItems);
        if (!TryDeserializeTable<BackupCreditNoteDto>(request.Backup.CreditNotes, out var creditNoteDtos, out var cnParseErr, "invalid_backup_data", "Credit note rows"))
            return new ImportResultDto(false, new(), cnParseErr);
        if (!TryDeserializeTable<BackupCreditNoteItemDto>(request.Backup.CreditNoteItems, out var creditNoteItemDtos, out var cniParseErr, "invalid_backup_data", "Credit note item rows"))
            return new ImportResultDto(false, new(), cniParseErr);
        if (!TryDeserializeTable<BackupDebitNoteDto>(request.Backup.DebitNotes, out var debitNoteDtos, out var dnParseErr, "invalid_backup_data", "Debit note rows"))
            return new ImportResultDto(false, new(), dnParseErr);
        if (!TryDeserializeTable<BackupDebitNoteItemDto>(request.Backup.DebitNoteItems, out var debitNoteItemDtos, out var dniParseErr, "invalid_backup_data", "Debit note item rows"))
            return new ImportResultDto(false, new(), dniParseErr);
        if (!TryDeserializeTable<BackupDeliveryChallanDto>(request.Backup.DeliveryChallans, out var deliveryChallanDtos, out var dcParseErr, "invalid_backup_data", "Delivery challan rows"))
            return new ImportResultDto(false, new(), dcParseErr);
        if (!TryDeserializeTable<BackupDeliveryChallanItemDto>(request.Backup.DeliveryChallanItems, out var deliveryChallanItemDtos, out var dciParseErr, "invalid_backup_data", "Delivery challan item rows"))
            return new ImportResultDto(false, new(), dciParseErr);
        if (!TryDeserializeTable<BackupPaymentReceiptDto>(request.Backup.PaymentReceipts, out var paymentReceiptDtos, out var prParseErr, "invalid_backup_data", "Payment receipt rows"))
            return new ImportResultDto(false, new(), prParseErr);
        if (!TryDeserializeTable<BackupExpenseCategoryDto>(
            request.Backup.ExpenseCategories,
            out var expenseCategoryDtos,
            out var expenseCategoryParseError,
            errorCode: "invalid_backup_data",
            tableLabel: "Expense category rows"))
        {
            return new ImportResultDto(false, new(), expenseCategoryParseError);
        }
        var expenseDtos = DeserializeTable<BackupExpenseDto>(request.Backup.Expenses);
        var liabilityDtos = DeserializeTable<BackupLiabilityDto>(request.Backup.Liabilities);
        var liabilityPaymentDtos = DeserializeTable<BackupLiabilityPaymentDto>(request.Backup.LiabilityPayments);
        var sequenceDtos = DeserializeTable<BackupInvoiceSequenceDto>(request.Backup.InvoiceSequences);
        if (!TryDeserializeTable<BackupInvoiceNumberRangeDto>(
            request.Backup.InvoiceNumberRanges,
            out var invoiceRangeDtos,
            out var invoiceRangeParseError,
            errorCode: "invalid_backup_data",
            tableLabel: "Invoice number range rows"))
        {
            return new ImportResultDto(false, new(), invoiceRangeParseError);
        }
        if (!TryDeserializeTable<BackupPaymentVerificationDto>(
            request.Backup.PaymentVerifications,
            out var paymentVerificationDtos,
            out var paymentVerificationParseError,
            errorCode: "invalid_backup_data",
            tableLabel: "Payment verification rows"))
        {
            return new ImportResultDto(false, new(), paymentVerificationParseError);
        }

        bool HasForeignTenant<T>(IEnumerable<T> rows, Func<T, Guid> selector) => rows.Any(x => selector(x) != tenantId);

        if (HasForeignTenant(locationTypeDtos, x => x.TenantId)
            || HasForeignTenant(branchDtos, x => x.TenantId)
            || HasForeignTenant(settingDtos, x => x.TenantId)
            || HasForeignTenant(roleDtos, x => x.TenantId)
            || HasForeignTenant(userDtos, x => x.TenantId)
            || HasForeignTenant(productDtos, x => x.TenantId)
            || HasForeignTenant(productCategoryDtos, x => x.TenantId)
            || HasForeignTenant(categoryAttributeDtos, x => x.TenantId)
            || HasForeignTenant(productVariantDtos, x => x.TenantId)
            || HasForeignTenant(productBarcodeDtos, x => x.TenantId)
            || HasForeignTenant(saleExchangeDtos, x => x.TenantId)
            || HasForeignTenant(saleExchangeItemDtos, x => x.TenantId)
            || HasForeignTenant(branchInvDtos, x => x.TenantId)
            || HasForeignTenant(supplierDtos, x => x.TenantId)
            || HasForeignTenant(importBatchDtos, x => x.TenantId)
            || HasForeignTenant(purchaseInvoiceDtos, x => x.TenantId)
            || HasForeignTenant(purchaseDtos, x => x.TenantId)
            || HasForeignTenant(imeiDtos, x => x.TenantId)
            || HasForeignTenant(transferDtos, x => x.TenantId)
            || HasForeignTenant(transferReceiptDtos, x => x.TenantId)
            || HasForeignTenant(transferDiscrepancyDtos, x => x.TenantId)
            || HasForeignTenant(stockCountSessionDtos, x => x.TenantId)
            || HasForeignTenant(stockCountLineDtos, x => x.TenantId)
            || HasForeignTenant(movementDtos, x => x.TenantId)
            || HasForeignTenant(customerDtos, x => x.TenantId)
            || HasForeignTenant(saleDtos, x => x.TenantId)
            || HasForeignTenant(saleItemDtos, x => x.TenantId)
            || HasForeignTenant(warrantyRegDtos, x => x.TenantId)
            || HasForeignTenant(pendingDiscrepancyDtos, x => x.TenantId)
            || HasForeignTenant(custPaymentDtos, x => x.TenantId)
            || HasForeignTenant(custAccountPaymentDtos, x => x.TenantId)
            || HasForeignTenant(custPaymentAllocationDtos, x => x.TenantId)
            || HasForeignTenant(custPaymentAllocationReversalDtos, x => x.TenantId)
            || HasForeignTenant(customerUdhaariDtos, x => x.TenantId)
            || HasForeignTenant(customerUdhaariReversalDtos, x => x.TenantId)
            || HasForeignTenant(paymentReminderDtos, x => x.TenantId)
            || HasForeignTenant(wasooliAssignmentDtos, x => x.TenantId)
            || HasForeignTenant(wasooliCollectionDtos, x => x.TenantId)
            || HasForeignTenant(wasooliDepositDtos, x => x.TenantId)
            || HasForeignTenant(workerCashLedgerDtos, x => x.TenantId)
            || HasForeignTenant(employeeAdvanceDtos, x => x.TenantId)
            || HasForeignTenant(employeeAdvanceLedgerDtos, x => x.TenantId)
            || HasForeignTenant(financialAccountDtos, x => x.TenantId)
            || HasForeignTenant(internalTransferDtos, x => x.TenantId)
            || HasForeignTenant(financialAccountLedgerDtos, x => x.TenantId)
            || HasForeignTenant(dailyCashSessionDtos, x => x.TenantId)
            || HasForeignTenant(dailyCashSessionEventDtos, x => x.TenantId)
            || HasForeignTenant(custLedgerDtos, x => x.TenantId)
            || HasForeignTenant(supplierTxnDtos, x => x.TenantId)
            || HasForeignTenant(supplierLedgerDtos, x => x.TenantId)
            || HasForeignTenant(supplierReturnDtos, x => x.TenantId)
            || HasForeignTenant(supplierReturnItemDtos, x => x.TenantId)
            || HasForeignTenant(creditNoteDtos, x => x.TenantId)
            || HasForeignTenant(creditNoteItemDtos, x => x.TenantId)
            || HasForeignTenant(debitNoteDtos, x => x.TenantId)
            || HasForeignTenant(debitNoteItemDtos, x => x.TenantId)
            || HasForeignTenant(deliveryChallanDtos, x => x.TenantId)
            || HasForeignTenant(deliveryChallanItemDtos, x => x.TenantId)
            || HasForeignTenant(paymentReceiptDtos, x => x.TenantId)
            || HasForeignTenant(expenseCategoryDtos, x => x.TenantId)
            || HasForeignTenant(expenseDtos, x => x.TenantId)
            || HasForeignTenant(liabilityDtos, x => x.TenantId)
            || HasForeignTenant(liabilityPaymentDtos, x => x.TenantId)
            || HasForeignTenant(approvalDtos, x => x.TenantId)
            || HasForeignTenant(deviceDtos, x => x.TenantId)
            || HasForeignTenant(encryptionKeyDtos, x => x.TenantId)
            || HasForeignTenant(diagDtos, x => x.TenantId)
            || HasForeignTenant(idempotencyKeyDtos, x => x.TenantId)
            || HasForeignTenant(sequenceDtos, x => x.TenantId)
            || HasForeignTenant(invoiceRangeDtos, x => x.TenantId)
            || HasForeignTenant(paymentVerificationDtos, x => x.TenantId))
        {
            return new ImportResultDto(false, new(), "cross_tenant_restore_not_allowed: Backup contains rows belonging to a different tenant.");
        }

        var customerEntities = new List<Customer>(customerDtos.Count);
        foreach (var c in customerDtos)
        {
            try
            {
                customerEntities.Add(Customer.Rehydrate(
                    c.Id, c.TenantId, c.Name, c.Phone, c.Gstin, c.TotalPurchases, c.CreditLimit, c.CreatedAt,
                    address: c.Address, labels: c.Labels, creditLimitBreachMode: c.CreditLimitBreachMode));
            }
            catch (DomainValidationException ex)
            {
                return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
            }
        }

        var custAccountPaymentEntities = new List<CustomerAccountPayment>(custAccountPaymentDtos.Count);
        foreach (var cap in custAccountPaymentDtos)
        {
            try
            {
                custAccountPaymentEntities.Add(CustomerAccountPayment.Rehydrate(
                    cap.Id, cap.TenantId, cap.CustomerId, cap.BranchId, cap.Amount, cap.PaymentMode,
                    cap.PaymentDate, cap.Reference, cap.Notes, cap.ReceivedBy, cap.CreatedAt,
                    cap.DeviceId, cap.OperationId, cap.IdempotencyKey, cap.PaymentAccountId));
            }
            catch (DomainValidationException ex)
            {
                return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
            }
        }

        var custPaymentAllocationEntities = new List<CustomerPaymentAllocation>(custPaymentAllocationDtos.Count);
        foreach (var cpa in custPaymentAllocationDtos)
        {
            try
            {
                custPaymentAllocationEntities.Add(CustomerPaymentAllocation.Rehydrate(
                    cpa.Id, cpa.TenantId, cpa.CustomerId, cpa.CustomerAccountPaymentId, cpa.SaleId,
                    cpa.SourceBranchId, cpa.TargetBranchId, cpa.AllocationBatchId, cpa.Amount,
                    cpa.AllocationType, cpa.AllocationDate, cpa.AllocatedBy, cpa.Notes, cpa.CreatedAt,
                    cpa.DeviceId, cpa.OperationId, cpa.IdempotencyKey, cpa.CustomerUdhaariId));
            }
            catch (DomainValidationException ex)
            {
                return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
            }
        }

        var custPaymentAllocationReversalEntities = new List<CustomerPaymentAllocationReversal>(custPaymentAllocationReversalDtos.Count);
        foreach (var rev in custPaymentAllocationReversalDtos)
        {
            try
            {
                custPaymentAllocationReversalEntities.Add(CustomerPaymentAllocationReversal.Rehydrate(
                    rev.Id, rev.TenantId, rev.CustomerId, rev.CustomerPaymentAllocationId,
                    rev.CustomerAccountPaymentId, rev.SaleId, rev.SourceBranchId, rev.TargetBranchId,
                    rev.Amount, rev.ReversalDate, rev.Reason, rev.ReversedBy, rev.CreatedAt, rev.CustomerUdhaariId));
            }
            catch (DomainValidationException ex)
            {
                return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
            }
        }

        var paymentReminderEntities = new List<PaymentReminder>(paymentReminderDtos.Count);
        foreach (var pr in paymentReminderDtos)
        {
            try
            {
                paymentReminderEntities.Add(PaymentReminder.Rehydrate(
                    pr.Id, pr.TenantId, pr.CustomerId, pr.BranchId, pr.SaleId, pr.Channel,
                    pr.AmountDueSnapshot, pr.DueDateSnapshot, pr.Notes, pr.SentByUserId,
                    pr.SentDate, pr.SentAt, pr.DeviceId, pr.OperationId, pr.IdempotencyKey, pr.CustomerUdhaariId));
            }
            catch (DomainValidationException ex)
            {
                return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
            }
        }

        var customerUdhaariEntities = new List<CustomerUdhaari>(customerUdhaariDtos.Count);
        foreach (var u in customerUdhaariDtos)
        {
            if (u.TenantId != tenantId)
                return new ImportResultDto(false, new(), "cross_tenant_restore_not_allowed: Backup contains customer udhaari rows belonging to a different tenant.");
            try
            {
                customerUdhaariEntities.Add(CustomerUdhaari.Rehydrate(
                    u.Id, u.TenantId, u.BranchId, u.CustomerId, u.UdhaariNumber, u.UdhaariType,
                    u.Amount, u.EntryDate, u.DueDate, u.Notes, u.Reference, u.PaymentMode,
                    u.PaymentAccountId, u.ApprovalRequestId, u.CreditLimitApprovalOverride,
                    u.CreatedBy, u.CreatedAt, u.DeviceId, u.OperationId, u.IdempotencyKey));
            }
            catch (DomainValidationException ex)
            {
                return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
            }
        }

        var customerUdhaariReversalEntities = new List<CustomerUdhaariReversal>(customerUdhaariReversalDtos.Count);
        foreach (var r in customerUdhaariReversalDtos)
        {
            if (r.TenantId != tenantId)
                return new ImportResultDto(false, new(), "cross_tenant_restore_not_allowed: Backup contains customer udhaari reversal rows belonging to a different tenant.");
            try
            {
                customerUdhaariReversalEntities.Add(CustomerUdhaariReversal.Rehydrate(
                    r.Id, r.TenantId, r.BranchId, r.CustomerId, r.CustomerUdhaariId,
                    r.Amount, r.ReversalDate, r.Reason, r.PaymentAccountId,
                    r.ReversedBy, r.ReversedAt, r.DeviceId, r.OperationId, r.IdempotencyKey));
            }
            catch (DomainValidationException ex)
            {
                return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
            }
        }

        var wasooliAssignmentEntities = new List<WasooliAssignment>(wasooliAssignmentDtos.Count);
        foreach (var wa in wasooliAssignmentDtos)
        {
            try
            {
                wasooliAssignmentEntities.Add(WasooliAssignment.Rehydrate(
                    wa.Id, wa.TenantId, wa.WorkerUserId, wa.CustomerId, wa.BranchId,
                    wa.TargetAmount, wa.DueDate, wa.Notes, wa.Status, wa.AssignedByUserId,
                    wa.CreatedAt, wa.UpdatedAt, wa.CompletedAt, wa.CancelledAt, wa.CancelledByUserId, wa.CancelReason));
            }
            catch (DomainValidationException ex)
            {
                return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
            }
        }

        var wasooliCollectionEntities = new List<WasooliCollection>(wasooliCollectionDtos.Count);
        foreach (var wc in wasooliCollectionDtos)
        {
            try
            {
                wasooliCollectionEntities.Add(WasooliCollection.Rehydrate(
                    wc.Id, wc.TenantId, wc.CustomerAccountPaymentId, wc.AssignmentId, wc.CustomerId, wc.BranchId,
                    wc.WorkerUserId, wc.EnteredByUserId, wc.Source, wc.Amount, wc.PaymentMode, wc.CollectionDate,
                    wc.CreatedAt, wc.Reference, wc.Notes, wc.DeviceId, wc.OperationId, wc.IdempotencyKey));
            }
            catch (DomainValidationException ex)
            {
                return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
            }
        }

        var wasooliDepositEntities = new List<WasooliDeposit>(wasooliDepositDtos.Count);
        foreach (var wd in wasooliDepositDtos)
        {
            try
            {
                wasooliDepositEntities.Add(WasooliDeposit.Rehydrate(
                    wd.Id, wd.TenantId, wd.WorkerUserId, wd.BranchId, wd.DeclaredDepositAmount,
                    wd.VerifiedAmount, wd.DiscrepancyAmount, wd.Source, wd.Status, wd.DepositDate,
                    wd.SubmittedByUserId, wd.SubmittedAt, wd.VerifiedByUserId, wd.VerifiedAt,
                    wd.Notes, wd.VerificationNotes, wd.DeviceId, wd.OperationId, wd.IdempotencyKey));
            }
            catch (DomainValidationException ex)
            {
                return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
            }
        }

        var workerCashLedgerEntities = new List<WorkerCashLedgerEntry>(workerCashLedgerDtos.Count);
        foreach (var wl in workerCashLedgerDtos)
        {
            try
            {
                workerCashLedgerEntities.Add(WorkerCashLedgerEntry.Rehydrate(
                    0, wl.TenantId, wl.WorkerUserId, wl.BranchId, wl.EntryType, wl.Debit, wl.Credit,
                    wl.EntryDate, wl.CollectionId, wl.DepositId, wl.RefId, wl.RecordedByUserId,
                    wl.CreatedAt, wl.DeviceId, wl.OperationId));
            }
            catch (DomainValidationException ex)
            {
                return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
            }
        }

        var savingsAccountEntities = new List<CustomerSavingsAccount>(savingsAccountDtos.Count);
        foreach (var sa in savingsAccountDtos)
        {
            try
            {
                savingsAccountEntities.Add(CustomerSavingsAccount.Rehydrate(
                    sa.Id, sa.TenantId, sa.CustomerId, sa.Status, sa.EnrolledAt, sa.ClosedAt,
                    sa.CreatedByUserId, sa.CreatedByDeviceId, sa.UpdatedAt));
            }
            catch (DomainValidationException ex)
            {
                return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
            }
        }

        var savingsLedgerEntities = new List<CustomerSavingsLedgerEntry>(savingsLedgerDtos.Count);
        foreach (var sl in savingsLedgerDtos)
        {
            try
            {
                if (decimal.Round(sl.Debit, 2) != sl.Debit
                    || decimal.Round(sl.Credit, 2) != sl.Credit
                    || sl.Debit > 9999999999999999.99m
                    || sl.Credit > 9999999999999999.99m)
                {
                    return new ImportResultDto(false, new(), "invalid_backup_data: Customer savings ledger amounts must have at most 2 decimal places and fit numeric(18,2).");
                }

                savingsLedgerEntities.Add(CustomerSavingsLedgerEntry.Rehydrate(
                    sl.Id, sl.TenantId, sl.SavingsAccountId, sl.CustomerId, sl.BranchId, sl.EntryType,
                    sl.Debit, sl.Credit, sl.EntryDate, sl.PaymentMode, sl.PaymentAccountId,
                    sl.Reference, sl.Notes, sl.SaleId, sl.CounterpartyCustomerId, sl.TransferGroupId,
                    sl.ReversedEntryId, sl.ApprovalRequestId, sl.ApprovedByUserId, sl.ApprovedByDeviceId,
                    sl.ApprovedAt, sl.RecordedByUserId, sl.DeviceId, sl.OperationId, sl.CreatedAt));
            }
            catch (DomainValidationException ex)
            {
                return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
            }
        }

        var savingsGiftEntities = new List<CustomerSavingsGift>(savingsGiftDtos.Count);
        foreach (var sg in savingsGiftDtos)
        {
            try
            {
                if (decimal.Round(sg.EstimatedValue, 2) != sg.EstimatedValue || sg.EstimatedValue > 9999999999999999.99m)
                    return new ImportResultDto(false, new(), "invalid_backup_data: Customer savings gift value must have at most 2 decimal places and fit numeric(18,2).");

                savingsGiftEntities.Add(CustomerSavingsGift.Rehydrate(
                    sg.Id, sg.TenantId, sg.SavingsAccountId, sg.CustomerId, sg.BranchId, sg.GiftType,
                    sg.SaleId, sg.OccasionName, sg.ProductId, sg.ProductVariantId, sg.ItemDescription,
                    sg.Quantity, sg.EstimatedValue, sg.StockDeducted, sg.Notes, sg.GivenDate,
                    sg.RecordedByUserId, sg.DeviceId, sg.OperationId, sg.CreatedAt));
            }
            catch (DomainValidationException ex)
            {
                return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
            }
        }

        var financialAccountEntities = new List<FinancialAccount>(financialAccountDtos.Count);
        foreach (var fa in financialAccountDtos)
        {
            try
            {
                financialAccountEntities.Add(FinancialAccount.Rehydrate(
                    fa.Id, fa.TenantId, fa.Code, fa.Name, fa.AccountType, fa.BranchId, fa.OwnerUserId,
                    fa.BankName, fa.AccountNumberLast4, fa.UpiVpa, fa.IsSystem, fa.IsActive,
                    fa.CreatedByUserId, fa.DeviceId, fa.CreatedAt, fa.UpdatedAt));
            }
            catch (DomainValidationException ex)
            {
                return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
            }
        }

        var internalTransferEntities = new List<InternalTransfer>(internalTransferDtos.Count);
        foreach (var it in internalTransferDtos)
        {
            try
            {
                internalTransferEntities.Add(InternalTransfer.Rehydrate(
                    it.Id, it.TenantId, it.TransferNumber, it.FromAccountId, it.FromBranchId,
                    it.ToAccountId, it.ToBranchId, it.Amount, it.TransferDate, it.Reference,
                    it.Notes, it.ReversalOfTransferId, it.ReversalReason, it.RecordedByUserId,
                    it.DeviceId, it.OperationId, it.IdempotencyKey, it.CreatedAt));
            }
            catch (DomainValidationException ex)
            {
                return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
            }
        }

        var financialAccountLedgerEntities = new List<FinancialAccountLedgerEntry>(financialAccountLedgerDtos.Count);
        foreach (var fl in financialAccountLedgerDtos)
        {
            try
            {
                financialAccountLedgerEntities.Add(FinancialAccountLedgerEntry.Rehydrate(
                    0, fl.TenantId, fl.AccountId, fl.BranchId, fl.EntryType, fl.Debit, fl.Credit,
                    fl.EntryDate, fl.TransferId, fl.RefType, fl.RefId, fl.Notes, fl.RecordedByUserId,
                    fl.DeviceId, fl.OperationId, fl.CreatedAt));
            }
            catch (DomainValidationException ex)
            {
                return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
            }
        }

        var dailyCashSessionEntities = new List<DailyCashSession>(dailyCashSessionDtos.Count);
        foreach (var ds in dailyCashSessionDtos)
        {
            try
            {
                dailyCashSessionEntities.Add(DailyCashSession.Rehydrate(
                    ds.Id, ds.TenantId, ds.BranchId, ds.BusinessDate, ds.Status, ds.OpeningCash,
                    ds.OpeningNotes, ds.OpenedByUserId, ds.OpenedByDeviceId, ds.OpenedAt,
                    ds.ExpectedClosingCash, ds.CountedClosingCash, ds.DiscrepancyAmount, ds.DiscrepancyReason,
                    ds.SubmittedByUserId, ds.SubmittedByDeviceId, ds.SubmittedAt,
                    ds.ApprovedByUserId, ds.ApprovedByDeviceId, ds.ApprovedAt, ds.ApprovalNotes,
                    ds.ClosedAt, ds.ReopenCount, ds.LastReopenedByUserId, ds.LastReopenedByDeviceId,
                    ds.LastReopenedAt, ds.LastReopenReason));
            }
            catch (DomainValidationException ex)
            {
                return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
            }
        }

        var dailyCashSessionEventEntities = new List<DailyCashSessionEvent>(dailyCashSessionEventDtos.Count);
        foreach (var de in dailyCashSessionEventDtos)
        {
            try
            {
                dailyCashSessionEventEntities.Add(DailyCashSessionEvent.Rehydrate(
                    0, de.TenantId, de.SessionId, de.BranchId, de.BusinessDate, de.EventType,
                    de.OpeningCash, de.ExpectedClosingCash, de.CountedClosingCash, de.DiscrepancyAmount,
                    de.Reason, de.ActorUserId, de.DeviceId, de.OperationId, de.CreatedAt));
            }
            catch (DomainValidationException ex)
            {
                return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
            }
        }

        var obSessionEntities = new List<OpeningBalanceMigrationSession>(obSessionDtos.Count);
        foreach (var os in obSessionDtos)
        {
            try
            {
                obSessionEntities.Add(OpeningBalanceMigrationSession.Rehydrate(
                    os.Id, os.TenantId, os.AsOfDate, os.Status, os.ControlTotalsJson,
                    os.SignedOffByUserId, os.SignedOffByDeviceId, os.SignedOffAt, os.SignOffNotes,
                    os.CreatedByUserId, os.CreatedAt, os.UpdatedAt));
            }
            catch (DomainValidationException ex)
            {
                return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
            }
        }

        var obBatchEntities = new List<OpeningBalanceBatch>(obBatchDtos.Count);
        foreach (var ob in obBatchDtos)
        {
            try
            {
                obBatchEntities.Add(OpeningBalanceBatch.Rehydrate(
                    ob.Id, ob.TenantId, ob.SessionId, ob.BatchNumber, ob.Category, ob.SourceFormat,
                    ob.FileName, ob.Status, ob.AsOfDate, ob.PayloadHash, ob.TotalRows, ob.ValidRows,
                    ob.InvalidRows, ob.DuplicateRows, ob.TotalAmount, ob.SubmittedByUserId,
                    ob.SubmittedByDeviceId, ob.OperationId, ob.PostedByUserId, ob.PostedByDeviceId,
                    ob.PostedAt, ob.CreatedAt, ob.UpdatedAt));
            }
            catch (DomainValidationException ex)
            {
                return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
            }
        }

        var obLineEntities = new List<OpeningBalanceStagedLine>(obLineDtos.Count);
        foreach (var ol in obLineDtos)
        {
            try
            {
                obLineEntities.Add(OpeningBalanceStagedLine.Rehydrate(
                    ol.Id, ol.TenantId, ol.BatchId, ol.LineNumber, ol.ExternalRef, ol.EntityKey,
                    ol.Amount, ol.Quantity, ol.UnitCost, ol.NormalizedDataJson, ol.IsValid, ol.IsDuplicate,
                    ol.ValidationErrorsJson, ol.PostedRefType, ol.PostedRefId, ol.CreatedAt));
            }
            catch (DomainValidationException ex)
            {
                return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
            }
        }

        var obJournalEntities = new List<OpeningBalanceJournalEntry>(obJournalDtos.Count);
        foreach (var oj in obJournalDtos)
        {
            try
            {
                obJournalEntities.Add(OpeningBalanceJournalEntry.Rehydrate(
                    0, oj.TenantId, oj.SessionId, oj.BatchId, oj.Category, oj.AccountCode, oj.AccountName,
                    oj.AccountSide, oj.Debit, oj.Credit, oj.EntryDate, oj.SubLedgerType, oj.SubLedgerRefId,
                    oj.EntityId, oj.BranchId, oj.Notes, oj.RecordedByUserId, oj.DeviceId, oj.OperationId, oj.CreatedAt));
            }
            catch (DomainValidationException ex)
            {
                return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
            }
        }

        var costPoolEntities = new List<InventoryCostPool>(costPoolDtos.Count);
        foreach (var cp in costPoolDtos)
        {
            try
            {
                costPoolEntities.Add(InventoryCostPool.Rehydrate(
                    cp.Id, cp.TenantId, cp.ProductId, cp.ProductVariantId,
                    cp.TotalQty, cp.AverageUnitCost, cp.LastRecognizedUnitCost, cp.UpdatedAt));
            }
            catch (DomainValidationException ex)
            {
                return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
            }
        }

        var costHistoryEntities = new List<InventoryCostHistory>(costHistoryDtos.Count);
        foreach (var ch in costHistoryDtos)
        {
            costHistoryEntities.Add(InventoryCostHistory.Rehydrate(
                ch.Id, ch.TenantId, ch.BranchId, ch.ProductId, ch.ProductVariantId, ch.PurchaseId,
                ch.PreviousAvgCost, ch.NewAvgCost, ch.PreviousTotalQty, ch.AddedQty, ch.NewTotalQty,
                ch.BasePurchaseRate, ch.Freight, ch.PurchaseDiscount, ch.NonCreditableTax,
                ch.OtherAdjustments, ch.TotalLandedCost, ch.RecognizedUnitCost,
                ch.CreatedAt, ch.CreatedBy, ch.DeviceId, ch.OperationId));
        }

        var employeeAdvanceEntities = new List<EmployeeAdvance>(employeeAdvanceDtos.Count);
        foreach (var ea in employeeAdvanceDtos)
        {
            try
            {
                if (decimal.Round(ea.PrincipalAmount, 2) != ea.PrincipalAmount || ea.PrincipalAmount > EmployeeAdvanceLimits.MaxAmount)
                    return new ImportResultDto(false, new(), "invalid_backup_data: Employee advance principal must have at most 2 decimal places and fit numeric(18,2).");

                employeeAdvanceEntities.Add(EmployeeAdvance.Rehydrate(
                    ea.Id, ea.TenantId, ea.EmployeeUserId, ea.BranchId, ea.AdvanceType, ea.PrincipalAmount,
                    ea.AdvanceDate, ea.Status, ea.Notes, ea.CreatedByUserId, ea.CreatedByDeviceId, ea.CreatedAt,
                    ea.ApprovedByUserId, ea.ApprovedByDeviceId, ea.ApprovedAt,
                    ea.DisbursedByUserId, ea.DisbursedByDeviceId, ea.DisbursedAt, ea.DisbursementDate,
                    ea.DisbursementPaymentMode, ea.DisbursementPaymentAccountId, ea.DisbursementReference,
                    ea.SettledAt, ea.CancelledByUserId, ea.CancelledByDeviceId, ea.CancelledAt, ea.CancelReason,
                    ea.UpdatedAt));
            }
            catch (DomainValidationException ex)
            {
                return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
            }
        }

        var employeeAdvanceLedgerEntities = new List<EmployeeAdvanceLedgerEntry>(employeeAdvanceLedgerDtos.Count);
        foreach (var eal in employeeAdvanceLedgerDtos)
        {
            try
            {
                if (decimal.Round(eal.Debit, 2) != eal.Debit
                    || decimal.Round(eal.Credit, 2) != eal.Credit
                    || eal.Debit > EmployeeAdvanceLimits.MaxAmount
                    || eal.Credit > EmployeeAdvanceLimits.MaxAmount)
                    return new ImportResultDto(false, new(), "invalid_backup_data: Employee advance ledger amounts must have at most 2 decimal places and fit numeric(18,2).");

                employeeAdvanceLedgerEntities.Add(EmployeeAdvanceLedgerEntry.Rehydrate(
                    eal.Id, eal.TenantId, eal.AdvanceId, eal.EmployeeUserId, eal.BranchId, eal.EntryType,
                    eal.Debit, eal.Credit, eal.EntryDate, eal.PaymentMode, eal.PaymentAccountId,
                    eal.LinkedExpenseId, eal.ReversedEntryId, eal.Reference, eal.Notes,
                    eal.RecordedByUserId, eal.DeviceId, eal.OperationId, eal.CreatedAt));
            }
            catch (DomainValidationException ex)
            {
                return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
            }
        }

        var snapshotIds = new RestoredSnapshotIds(
            Products: productDtos.Select(p => p.Id).ToHashSet(),
            AdjustmentProductByMovementId: movementDtos
                .Where(m => string.Equals(m.MovementType, MovementType.Adjustment, StringComparison.OrdinalIgnoreCase))
                .ToDictionary(m => m.Id, m => m.ProductId),
            Purchases: purchaseDtos.Select(p => p.Id).ToHashSet(),
            ImportBatches: importBatchDtos.Select(ib => ib.Id).ToHashSet(),
            Transfers: transferDtos.Select(t => t.Id).ToHashSet(),
            ReceivedTransfers: transferDtos.Where(t => string.Equals(t.Status, TransferStatus.Received, StringComparison.OrdinalIgnoreCase)).Select(t => t.Id).ToHashSet(),
            TransferReceipts: transferReceiptDtos.Select(r => r.Id).ToHashSet(),
            DispatchedTransfers: transferDtos.Where(t => !string.Equals(t.Status, TransferStatus.Draft, StringComparison.OrdinalIgnoreCase)).Select(t => t.Id).ToHashSet(),
            ClosedDiscrepancyTransfers: transferDtos.Where(t => string.Equals(t.Status, TransferStatus.ClosedWithDiscrepancy, StringComparison.OrdinalIgnoreCase)).Select(t => t.Id).ToHashSet(),
            Sales: saleDtos.Select(s => s.Id).ToHashSet(),
            VoidedSales: saleDtos.Where(s => string.Equals(s.Status, SaleStatus.Voided, StringComparison.OrdinalIgnoreCase)).Select(s => s.Id).ToHashSet(),
            RefundedSales: saleDtos.Where(s => string.Equals(s.Status, SaleStatus.Refunded, StringComparison.OrdinalIgnoreCase)).Select(s => s.Id).ToHashSet(),
            SaleRefundMovements: movementDtos
                .Where(m => (string.Equals(m.MovementType, MovementType.SaleRefund, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(m.MovementType, MovementType.SaleRefundDamaged, StringComparison.OrdinalIgnoreCase))
                    && Guid.TryParse(m.RefId, out _))
                .Select(m => (m.Id, Guid.Parse(m.RefId)))
                .ToHashSet(),
            RefundLedgerSaleIds: custLedgerDtos
                .Where(cl => string.Equals(cl.EntryType, CustomerLedgerEntryType.Refund, StringComparison.OrdinalIgnoreCase)
                    && Guid.TryParse(cl.RefId, out _))
                .Select(cl => Guid.Parse(cl.RefId!))
                .ToHashSet(),
            CustomerPayments: custPaymentDtos.Select(cp => cp.Id).ToHashSet(),
            CustomerAccountPayments: custAccountPaymentDtos.Select(cap => cap.Id).ToHashSet(),
            CustomerPaymentAllocationBatches: custPaymentAllocationDtos.Select(cpa => cpa.AllocationBatchId).ToHashSet(),
            CustomerUdhaari: customerUdhaariDtos.Select(u => u.Id).ToHashSet(),
            CustomerUdhaariReversals: customerUdhaariReversalDtos.Select(r => r.Id).ToHashSet(),
            ApprovalRequests: approvalDtos.Select(a => a.Id).ToHashSet(),
            PaymentReminders: paymentReminderDtos.Select(pr => pr.Id).ToHashSet(),
            WasooliAssignments: wasooliAssignmentDtos.Select(wa => wa.Id).ToHashSet(),
            WasooliCollections: wasooliCollectionDtos.Select(wc => wc.Id).ToHashSet(),
            WasooliDeposits: wasooliDepositDtos.Select(wd => wd.Id).ToHashSet(),
            VerifiedWasooliDeposits: wasooliDepositEntities.Where(wd => wd.Status == WasooliDepositStatus.Verified).Select(wd => wd.Id).ToHashSet(),
            RejectedWasooliDeposits: wasooliDepositEntities.Where(wd => wd.Status == WasooliDepositStatus.Rejected).Select(wd => wd.Id).ToHashSet(),
            EmployeeAdvances: employeeAdvanceEntities.Select(ea => ea.Id).ToHashSet(),
            EmployeeAdvanceLedgerEntries: employeeAdvanceLedgerEntities.Select(eal => eal.Id).ToHashSet(),
            CustomerSavingsAccounts: savingsAccountEntities.Select(sa => sa.Id).ToHashSet(),
            CustomerSavingsLedgerEntries: savingsLedgerEntities.Select(sl => sl.Id).ToHashSet(),
            CustomerSavingsGifts: savingsGiftEntities.Select(sg => sg.Id).ToHashSet(),
            FinancialAccounts: financialAccountEntities.Select(a => a.Id).ToHashSet(),
            InternalTransfers: internalTransferEntities.Select(t => t.Id).ToHashSet(),
            DailyCashSessions: dailyCashSessionEntities.Select(s => s.Id).ToHashSet(),
            Customers: customerDtos.Select(c => c.Id).ToHashSet(),
            SupplierTransactions: supplierTxnDtos.Select(st => st.Id).ToHashSet(),
            SupplierReturns: supplierReturnDtos.Select(sr => sr.Id).ToHashSet(),
            Expenses: expenseDtos.Select(e => e.Id).ToHashSet(),
            Liabilities: liabilityDtos.Select(l => l.Id).ToHashSet(),
            LiabilityPayments: liabilityPaymentDtos.Select(lp => lp.Id).ToHashSet(),
            DiagnosticReports: diagEntities.Select(dr => dr.Id).ToHashSet(),
            EncryptionKeysById: encryptionKeyEntities.ToDictionary(k => k.Id),
            StockCountSessions: stockCountSessionDtos.Select(s => s.Id).ToHashSet(),
            ReconciledStockCountSessions: stockCountSessionDtos
                .Where(s => string.Equals(s.Status, StockCountStatus.Reconciled, StringComparison.OrdinalIgnoreCase))
                .Select(s => s.Id).ToHashSet(),
            CancelledStockCountSessions: stockCountSessionDtos
                .Where(s => string.Equals(s.Status, StockCountStatus.Cancelled, StringComparison.OrdinalIgnoreCase))
                .Select(s => s.Id).ToHashSet(),
            ResolvedPendingStockDiscrepancies: pendingDiscrepancyDtos
                .Where(d => string.Equals(d.Status, StockDiscrepancyStatus.Resolved, StringComparison.OrdinalIgnoreCase))
                .Select(d => d.Id).ToHashSet(),
            DocumentAttachments: orderedDocumentAttachments.Select(d => d.Id).ToHashSet(),
            RemovedDocumentAttachments: orderedDocumentAttachments
                .Where(d => d.Status == DocumentAttachmentStatus.Removed)
                .Select(d => d.Id).ToHashSet(),
            OpeningBalanceSessions: obSessionEntities.Select(s => s.Id).ToHashSet(),
            CompletedOpeningBalanceSessions: obSessionEntities
                .Where(s => s.IsCompleted)
                .Select(s => s.Id).ToHashSet(),
            OpeningBalanceBatches: obBatchEntities.Select(b => b.Id).ToHashSet(),
            PostedOpeningBalanceBatches: obBatchEntities
                .Where(b => b.Status == OpeningBalanceBatchStatus.Posted)
                .Select(b => b.Id).ToHashSet(),
            CreditNotes: creditNoteDtos.Select(cn => cn.Id).ToHashSet(),
            DebitNotes: debitNoteDtos.Select(dn => dn.Id).ToHashSet(),
            DeliveryChallans: deliveryChallanDtos.Select(dc => dc.Id).ToHashSet(),
            PaymentReceipts: paymentReceiptDtos.Select(pr => pr.Id).ToHashSet(),
            InvoiceNumberRanges: invoiceRangeDtos.Select(r => r.Id).ToHashSet(),
            PaymentVerifications: paymentVerificationDtos.Select(v => v.Id).ToHashSet());

        var idempotencyEntities = hasExplicitIdempotencyKeys
            ? rawIdempotencyEntities
                .Where(ik => ReferencesRestoredSnapshot(ik, snapshotIds))
                .DistinctBy(ik => (ik.TenantId, ik.UserId, ik.Endpoint, ik.Key))
                .ToList()
            : new List<IdempotencyRecord>();

        var importedBranchIds = branchDtos.Select(b => b.Id).ToHashSet();
        var importedRoleIds = roleDtos.Select(r => r.Id).ToHashSet();
        var importedUserIds = userDtos.Select(u => u.Id).ToHashSet();
        var importedLocationTypeIds = locationTypeDtos.Select(lt => lt.Id).ToHashSet();
        var importedSaleItemIds = saleItemDtos.Select(si => si.Id).ToHashSet();
        var importedCustomerIds = customerDtos.Select(c => c.Id).ToHashSet();
        var importedImeiIds = imeiDtos.Select(i => i.Id).ToHashSet();
        var variantProductById = new Dictionary<Guid, Guid>(productVariantDtos.Count);
        foreach (var p in productDtos)
        {
            try
            {
                Product.ValidateAndReturnSavingsSpecialPrice(p.SavingsSpecialPrice);
            }
            catch (DomainValidationException ex)
            {
                return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
            }
        }

        foreach (var v in productVariantDtos)
        {
            if (v.SellPrice < 0m || v.PurchasePrice < 0m || v.WholesalePrice is < 0m || v.MinimumSellingPrice is < 0m)
            {
                return new ImportResultDto(false, new(), "invalid_backup_data: Product variant contains negative pricing.");
            }
            try
            {
                Product.ValidateAndReturnSavingsSpecialPrice(v.SavingsSpecialPrice);
            }
            catch (DomainValidationException ex)
            {
                return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
            }
            if (!snapshotIds.Products.Contains(v.ProductId))
            {
                return new ImportResultDto(false, new(), "invalid_backup_reference: Product variant references a product outside the restored tenant.");
            }
            variantProductById[v.Id] = v.ProductId;
        }

        if (branchInvDtos.Any(bi =>
                bi.ProductVariantId.HasValue
                && (!variantProductById.TryGetValue(bi.ProductVariantId.Value, out var biVariantProductId)
                    || biVariantProductId != bi.ProductId)))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Branch inventory references a variant that does not belong to its product.");
        }

        if (warrantyRegDtos.Any(w =>
                !importedBranchIds.Contains(w.BranchId)
                || !snapshotIds.Sales.Contains(w.SaleId)
                || !importedSaleItemIds.Contains(w.SaleItemId)
                || !snapshotIds.Products.Contains(w.ProductId)
                || (w.CustomerId.HasValue && !importedCustomerIds.Contains(w.CustomerId.Value))
                || (w.InventoryImeiId.HasValue && !importedImeiIds.Contains(w.InventoryImeiId.Value))))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Warranty registration references a record outside the restored tenant.");
        }

        if (pendingDiscrepancyDtos.Any(d =>
                !importedBranchIds.Contains(d.BranchId)
                || !snapshotIds.Sales.Contains(d.SaleId)
                || !importedSaleItemIds.Contains(d.SaleItemId)
                || !snapshotIds.Products.Contains(d.ProductId)
                || (d.ProductVariantId.HasValue
                    && (!variantProductById.TryGetValue(d.ProductVariantId.Value, out var discVariantProductId)
                        || discVariantProductId != d.ProductId))))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Pending stock discrepancy references a record outside the restored tenant.");
        }

        if (custAccountPaymentDtos.GroupBy(p => p.Id).Any(g => g.Count() > 1))
        {
            return new ImportResultDto(false, new(), "invalid_backup_data: Backup contains duplicate customer account payment IDs.");
        }

        if (custAccountPaymentEntities
                .Where(p => p.IdempotencyKey != null)
                .GroupBy(p => (p.CustomerId, p.ReceivedBy, Key: p.IdempotencyKey!))
                .Any(g => g.Count() > 1))
        {
            return new ImportResultDto(false, new(), "invalid_backup_data: Backup contains duplicate customer account payment idempotency keys.");
        }

        if (custPaymentAllocationDtos.GroupBy(a => a.Id).Any(g => g.Count() > 1))
        {
            return new ImportResultDto(false, new(), "invalid_backup_data: Backup contains duplicate customer payment allocation IDs.");
        }

        if (custPaymentAllocationReversalDtos.GroupBy(r => r.Id).Any(g => g.Count() > 1)
            || custPaymentAllocationReversalDtos.GroupBy(r => r.CustomerPaymentAllocationId).Any(g => g.Count() > 1))
        {
            return new ImportResultDto(false, new(), "invalid_backup_data: Backup contains duplicate customer payment allocation reversal records.");
        }

        if (paymentReminderDtos.GroupBy(r => r.Id).Any(g => g.Count() > 1))
        {
            return new ImportResultDto(false, new(), "invalid_backup_data: Backup contains duplicate payment reminder IDs.");
        }

        if (customerUdhaariDtos.GroupBy(u => u.Id).Any(g => g.Count() > 1)
            || customerUdhaariDtos.GroupBy(u => u.UdhaariNumber, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
        {
            return new ImportResultDto(false, new(), "invalid_backup_data: Backup contains duplicate customer udhaari IDs or numbers.");
        }

        if (customerUdhaariReversalDtos.GroupBy(r => r.Id).Any(g => g.Count() > 1))
        {
            return new ImportResultDto(false, new(), "invalid_backup_data: Backup contains duplicate customer udhaari reversal IDs.");
        }

        if (paymentReminderEntities
            .Where(r => r.IdempotencyKey is not null)
            .GroupBy(r => (r.CustomerId, r.SentByUserId, r.IdempotencyKey))
            .Any(g => g.Count() > 1))
        {
            return new ImportResultDto(false, new(), "invalid_backup_data: Backup contains duplicate payment reminder idempotency keys.");
        }

        if (wasooliAssignmentDtos.GroupBy(a => a.Id).Any(g => g.Count() > 1)
            || wasooliCollectionDtos.GroupBy(c => c.Id).Any(g => g.Count() > 1)
            || wasooliCollectionDtos.GroupBy(c => c.CustomerAccountPaymentId).Any(g => g.Count() > 1)
            || wasooliDepositDtos.GroupBy(d => d.Id).Any(g => g.Count() > 1))
        {
            return new ImportResultDto(false, new(), "invalid_backup_data: Backup contains duplicate wasooli record IDs or payment links.");
        }

        if (wasooliAssignmentEntities
            .Where(a => a.Status == WasooliAssignmentStatus.Active)
            .GroupBy(a => (a.WorkerUserId, a.CustomerId, BranchKey: a.BranchId ?? Guid.Empty))
            .Any(g => g.Count() > 1))
        {
            return new ImportResultDto(false, new(), "invalid_backup_data: Backup contains duplicate active wasooli assignments.");
        }

        if (wasooliAssignmentEntities.Any(a =>
                !importedUserIds.Contains(a.WorkerUserId)
                || !importedCustomerIds.Contains(a.CustomerId)
                || !importedUserIds.Contains(a.AssignedByUserId)
                || (a.BranchId.HasValue && !importedBranchIds.Contains(a.BranchId.Value))
                || (a.CancelledByUserId.HasValue && !importedUserIds.Contains(a.CancelledByUserId.Value))))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Wasooli assignment references a record outside the restored tenant.");
        }

        var accountPaymentById = custAccountPaymentEntities.ToDictionary(p => p.Id);
        var wasooliAssignmentById = wasooliAssignmentEntities.ToDictionary(a => a.Id);
        if (wasooliCollectionEntities.Any(c =>
                !accountPaymentById.TryGetValue(c.CustomerAccountPaymentId, out var linkedPay)
                || linkedPay.CustomerId != c.CustomerId
                || linkedPay.BranchId != c.BranchId
                || linkedPay.Amount != c.Amount
                || !string.Equals(linkedPay.PaymentMode, c.PaymentMode, StringComparison.OrdinalIgnoreCase)
                || (c.AssignmentId.HasValue && (
                    !wasooliAssignmentById.TryGetValue(c.AssignmentId.Value, out var linkedAssignment)
                    || linkedAssignment.CustomerId != c.CustomerId
                    || linkedAssignment.WorkerUserId != c.WorkerUserId
                    || (linkedAssignment.BranchId.HasValue && linkedAssignment.BranchId.Value != c.BranchId)))
                || !importedCustomerIds.Contains(c.CustomerId)
                || !importedBranchIds.Contains(c.BranchId)
                || !importedUserIds.Contains(c.WorkerUserId)
                || !importedUserIds.Contains(c.EnteredByUserId)))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Wasooli collection references a record outside the restored tenant or mismatches its linked payment or assignment.");
        }

        if (wasooliDepositEntities.Any(d =>
                !importedUserIds.Contains(d.WorkerUserId)
                || !importedBranchIds.Contains(d.BranchId)
                || !importedUserIds.Contains(d.SubmittedByUserId)
                || (d.VerifiedByUserId.HasValue && !importedUserIds.Contains(d.VerifiedByUserId.Value))))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Wasooli deposit references a record outside the restored tenant.");
        }

        var wasooliCollectionById = wasooliCollectionEntities.ToDictionary(c => c.Id);
        var wasooliDepositById = wasooliDepositEntities.ToDictionary(d => d.Id);
        var ledgerCollectionIds = new HashSet<Guid>();
        var ledgerDepositIds = new HashSet<Guid>();
        foreach (var l in workerCashLedgerEntities)
        {
            if (!importedUserIds.Contains(l.WorkerUserId)
                || !importedBranchIds.Contains(l.BranchId)
                || !importedUserIds.Contains(l.RecordedByUserId))
            {
                return new ImportResultDto(false, new(), "invalid_backup_reference: Worker cash ledger entry references a record outside the restored tenant.");
            }

            if (l.EntryType == WorkerCashLedgerEntryType.OpeningBalance)
            {
                if (l.Debit <= 0m || l.Credit != 0m || l.CollectionId.HasValue || l.DepositId.HasValue)
                {
                    return new ImportResultDto(false, new(), "invalid_backup_data: Worker cash OpeningBalance entry must have positive debit and no collection/deposit link.");
                }
            }
            else if (l.CollectionId.HasValue)
            {
                if (!wasooliCollectionById.TryGetValue(l.CollectionId.Value, out var srcCol)
                    || !srcCol.IsCash
                    || !ledgerCollectionIds.Add(srcCol.Id))
                {
                    return new ImportResultDto(false, new(), "invalid_backup_data: Worker cash ledger debit references a missing, non-cash, or duplicated collection.");
                }

                var expectedType = srcCol.Source == WasooliCollectionSource.OwnerDirectEntry
                    ? WorkerCashLedgerEntryType.OwnerDirectEntryIn
                    : WorkerCashLedgerEntryType.CollectionDeclared;
                if (l.EntryType != expectedType
                    || l.Debit != srcCol.Amount
                    || l.Credit != 0m
                    || l.WorkerUserId != srcCol.WorkerUserId
                    || l.BranchId != srcCol.BranchId)
                {
                    return new ImportResultDto(false, new(), "invalid_backup_data: Worker cash ledger debit does not match its source cash collection.");
                }
            }
            else if (l.DepositId.HasValue)
            {
                if (!wasooliDepositById.TryGetValue(l.DepositId.Value, out var srcDep)
                    || srcDep.Status != WasooliDepositStatus.Verified
                    || !srcDep.VerifiedAmount.HasValue
                    || !ledgerDepositIds.Add(srcDep.Id))
                {
                    return new ImportResultDto(false, new(), "invalid_backup_data: Worker cash ledger credit references a missing, unverified, or duplicated deposit.");
                }

                var expectedType = srcDep.Source == WasooliDepositSource.OwnerDirectEntry
                    ? WorkerCashLedgerEntryType.OwnerDirectDepositOut
                    : WorkerCashLedgerEntryType.DepositVerified;
                if (l.EntryType != expectedType
                    || l.Credit != srcDep.VerifiedAmount.Value
                    || l.Debit != 0m
                    || l.WorkerUserId != srcDep.WorkerUserId
                    || l.BranchId != srcDep.BranchId)
                {
                    return new ImportResultDto(false, new(), "invalid_backup_data: Worker cash ledger credit does not match its source verified deposit.");
                }
            }
            else
            {
                return new ImportResultDto(false, new(), "invalid_backup_data: Worker cash ledger entry must link to a collection or deposit.");
            }
        }

        // Require exact 1:1 ledger coverage whenever any cash wasooli event exists in the backup.
        if (wasooliCollectionEntities.Any(c => c.IsCash && !ledgerCollectionIds.Contains(c.Id))
            || wasooliDepositEntities.Any(d => d.Status == WasooliDepositStatus.Verified && !ledgerDepositIds.Contains(d.Id)))
        {
            return new ImportResultDto(false, new(), "invalid_backup_data: Backup is missing worker cash ledger postings for one or more cash collections or verified deposits.");
        }

        // Pre-delete validation for Employee Advances & Ledger Entries
        if (employeeAdvanceEntities.GroupBy(a => a.Id).Any(g => g.Count() > 1)
            || employeeAdvanceLedgerEntities.GroupBy(e => e.Id).Any(g => g.Count() > 1))
        {
            return new ImportResultDto(false, new(), "invalid_backup_data: Backup contains duplicate employee advance or ledger entry IDs.");
        }

        var importedExpenseIdsForAdvances = expenseDtos.Select(e => e.Id).ToHashSet();
        if (employeeAdvanceEntities.Any(a =>
                !importedUserIds.Contains(a.EmployeeUserId)
                || !importedUserIds.Contains(a.CreatedByUserId)
                || !importedUserIds.Contains(a.ApprovedByUserId)
                || (a.DisbursedByUserId.HasValue && !importedUserIds.Contains(a.DisbursedByUserId.Value))
                || (a.CancelledByUserId.HasValue && !importedUserIds.Contains(a.CancelledByUserId.Value))
                || (a.BranchId.HasValue && !importedBranchIds.Contains(a.BranchId.Value))))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Employee advance references a record outside the restored tenant.");
        }

        var empAdvancesById = employeeAdvanceEntities.ToDictionary(a => a.Id);
        var empLedgerById = employeeAdvanceLedgerEntities.ToDictionary(e => e.Id);
        if (employeeAdvanceLedgerEntities
                .Where(e => e.ReversedEntryId.HasValue)
                .GroupBy(e => e.ReversedEntryId!.Value)
                .Any(g => g.Count() > 1))
        {
            return new ImportResultDto(false, new(), "invalid_backup_data: Backup reverses the same employee advance ledger entry more than once.");
        }
        if (employeeAdvanceLedgerEntities
                .Where(e => e.EntryType == EmployeeAdvanceLedgerEntryType.Disbursement)
                .GroupBy(e => e.AdvanceId)
                .Any(g => g.Count() > 1))
        {
            return new ImportResultDto(false, new(), "invalid_backup_data: Backup contains multiple disbursement entries for the same employee advance.");
        }

        foreach (var e in employeeAdvanceLedgerEntities)
        {
            if (!empAdvancesById.TryGetValue(e.AdvanceId, out var adv)
                || adv.EmployeeUserId != e.EmployeeUserId
                || !importedUserIds.Contains(e.RecordedByUserId)
                || (e.BranchId.HasValue && !importedBranchIds.Contains(e.BranchId.Value))
                || (e.LinkedExpenseId.HasValue && !importedExpenseIdsForAdvances.Contains(e.LinkedExpenseId.Value)))
            {
                return new ImportResultDto(false, new(), "invalid_backup_reference: Employee advance ledger entry references an invalid or cross-tenant record.");
            }

            if (e.ReversedEntryId.HasValue)
            {
                if (!empLedgerById.TryGetValue(e.ReversedEntryId.Value, out var orig)
                    || orig.AdvanceId != e.AdvanceId
                    || orig.EmployeeUserId != e.EmployeeUserId)
                {
                    return new ImportResultDto(false, new(), "invalid_backup_reference: Employee advance reversal does not match its original entry.");
                }

                var validReversal =
                    (e.EntryType == EmployeeAdvanceLedgerEntryType.DisbursementReversal
                        && orig.EntryType == EmployeeAdvanceLedgerEntryType.Disbursement
                        && e.Credit == orig.Debit)
                    || (e.EntryType == EmployeeAdvanceLedgerEntryType.RepaymentReversal
                        && orig.EntryType is EmployeeAdvanceLedgerEntryType.Repayment or EmployeeAdvanceLedgerEntryType.SalaryDeduction
                        && e.Debit == orig.Credit);
                if (!validReversal)
                {
                    return new ImportResultDto(false, new(), "invalid_backup_data: Employee advance reversal type or amount does not match its original entry.");
                }
            }
        }

        var empLedgerByAdvance = employeeAdvanceLedgerEntities
            .GroupBy(e => e.AdvanceId)
            .ToDictionary(g => g.Key, g => g.ToList());
        foreach (var adv in employeeAdvanceEntities)
        {
            var advEntries = empLedgerByAdvance.GetValueOrDefault(adv.Id) ?? [];
            var netDisbursed = advEntries.Sum(e => e.EntryType == EmployeeAdvanceLedgerEntryType.Disbursement ? e.Debit
                : e.EntryType == EmployeeAdvanceLedgerEntryType.DisbursementReversal ? -e.Credit : 0m);
            var outstanding = advEntries.Sum(e => e.Debit - e.Credit);
            if (outstanding < 0m)
                return new ImportResultDto(false, new(), "invalid_backup_data: Employee advance ledger results in a negative receivable balance.");
            if (adv.Status == EmployeeAdvanceStatus.Approved && advEntries.Count > 0)
                return new ImportResultDto(false, new(), "invalid_backup_data: Approved employee advance cannot have ledger entries.");
            if (adv.Status == EmployeeAdvanceStatus.Disbursed && (netDisbursed != adv.PrincipalAmount || outstanding <= 0m))
                return new ImportResultDto(false, new(), "invalid_backup_data: Disbursed employee advance ledger balance does not match status.");
            if (adv.Status == EmployeeAdvanceStatus.Settled && (netDisbursed != adv.PrincipalAmount || outstanding != 0m))
                return new ImportResultDto(false, new(), "invalid_backup_data: Settled employee advance ledger balance does not match status.");
            if (adv.Status == EmployeeAdvanceStatus.Cancelled && outstanding != 0m)
                return new ImportResultDto(false, new(), "invalid_backup_data: Cancelled employee advance must have zero outstanding balance.");
        }

        // Pre-validate CustomerSavings accounts, append-only ledger entries, and gifts before deletion.
        var importedApprovalIdsForSavings = approvalDtos.Select(a => a.Id).ToHashSet();
        var importedProductIdsForSavings = productDtos.Select(p => p.Id).ToHashSet();
        var importedSaleIdsForSavings = saleDtos.Select(s => s.Id).ToHashSet();

        if (savingsAccountEntities.Any(sa => sa.TenantId != tenantId)
            || savingsLedgerEntities.Any(sl => sl.TenantId != tenantId)
            || savingsGiftEntities.Any(sg => sg.TenantId != tenantId))
        {
            return new ImportResultDto(false, new(), "invalid_backup_tenant: Customer savings rows must belong to the target tenant.");
        }

        if (savingsAccountEntities.GroupBy(sa => sa.Id).Any(g => g.Count() > 1)
            || savingsAccountEntities.GroupBy(sa => sa.CustomerId).Any(g => g.Count() > 1)
            || savingsLedgerEntities.GroupBy(sl => sl.Id).Any(g => g.Count() > 1)
            || savingsGiftEntities.GroupBy(sg => sg.Id).Any(g => g.Count() > 1))
        {
            return new ImportResultDto(false, new(), "invalid_backup_data: Backup contains duplicate customer savings records.");
        }

        var savingsAccountsById = savingsAccountEntities.ToDictionary(sa => sa.Id);
        var savingsLedgerById = savingsLedgerEntities.ToDictionary(sl => sl.Id);

        if (savingsAccountEntities.Any(sa => !importedCustomerIds.Contains(sa.CustomerId) || !importedUserIds.Contains(sa.CreatedByUserId)))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Customer savings account references an invalid or cross-tenant record.");
        }

        if (savingsLedgerEntities.Where(e => e.ReversedEntryId.HasValue).GroupBy(e => e.ReversedEntryId!.Value).Any(g => g.Count() > 1)
            || savingsLedgerEntities.Where(e => e.ApprovalRequestId.HasValue).GroupBy(e => e.ApprovalRequestId!.Value).Any(g => g.Count() > 1)
            || savingsLedgerEntities.Where(e => e.TransferGroupId.HasValue).GroupBy(e => (e.TransferGroupId!.Value, e.EntryType)).Any(g => g.Count() > 1))
        {
            return new ImportResultDto(false, new(), "invalid_backup_data: Backup contains duplicate savings reversal, approval, or transfer links.");
        }

        foreach (var sl in savingsLedgerEntities)
        {
            if (!savingsAccountsById.TryGetValue(sl.SavingsAccountId, out var acc)
                || acc.CustomerId != sl.CustomerId
                || !importedUserIds.Contains(sl.RecordedByUserId)
                || (sl.BranchId.HasValue && !importedBranchIds.Contains(sl.BranchId.Value))
                || (sl.SaleId.HasValue && !importedSaleIdsForSavings.Contains(sl.SaleId.Value))
                || (sl.CounterpartyCustomerId.HasValue && !importedCustomerIds.Contains(sl.CounterpartyCustomerId.Value))
                || (sl.ApprovalRequestId.HasValue && !importedApprovalIdsForSavings.Contains(sl.ApprovalRequestId.Value))
                || (sl.ApprovedByUserId.HasValue && !importedUserIds.Contains(sl.ApprovedByUserId.Value)))
            {
                return new ImportResultDto(false, new(), "invalid_backup_reference: Customer savings ledger entry references an invalid or cross-tenant record.");
            }

            if (sl.ReversedEntryId.HasValue)
            {
                if (!savingsLedgerById.TryGetValue(sl.ReversedEntryId.Value, out var orig)
                    || orig.SavingsAccountId != sl.SavingsAccountId
                    || orig.EntryType != SavingsLedgerEntryType.Redemption
                    || orig.SaleId != sl.SaleId
                    || orig.Debit != sl.Credit)
                {
                    return new ImportResultDto(false, new(), "invalid_backup_data: Customer savings redemption reversal does not match its original entry.");
                }
            }
        }

        var salesByIdForSavings = saleDtos.ToDictionary(s => s.Id);
        var variantsByIdForSavings = productVariantDtos.ToDictionary(v => v.Id);

        foreach (var sg in savingsGiftEntities)
        {
            if (!savingsAccountsById.TryGetValue(sg.SavingsAccountId, out var acc)
                || acc.CustomerId != sg.CustomerId
                || !importedBranchIds.Contains(sg.BranchId)
                || !importedUserIds.Contains(sg.RecordedByUserId)
                || (sg.SaleId.HasValue && (!salesByIdForSavings.TryGetValue(sg.SaleId.Value, out var linkedSale) || linkedSale.CustomerId != sg.CustomerId))
                || (sg.ProductId.HasValue && !importedProductIdsForSavings.Contains(sg.ProductId.Value))
                || (sg.ProductVariantId.HasValue && (!sg.ProductId.HasValue
                    || !variantsByIdForSavings.TryGetValue(sg.ProductVariantId.Value, out var linkedVariant)
                    || linkedVariant.ProductId != sg.ProductId.Value)))
            {
                return new ImportResultDto(false, new(), "invalid_backup_reference: Customer savings gift references an invalid, mismatched, or cross-tenant record.");
            }
        }

        foreach (var transferGroup in savingsLedgerEntities.Where(e => e.TransferGroupId.HasValue).GroupBy(e => e.TransferGroupId!.Value))
        {
            var outRow = transferGroup.SingleOrDefault(e => e.EntryType == SavingsLedgerEntryType.TransferOut);
            var inRow = transferGroup.SingleOrDefault(e => e.EntryType == SavingsLedgerEntryType.TransferIn);
            if (outRow is null || inRow is null
                || outRow.Debit != inRow.Credit
                || outRow.CounterpartyCustomerId != inRow.CustomerId
                || inRow.CounterpartyCustomerId != outRow.CustomerId)
            {
                return new ImportResultDto(false, new(), "invalid_backup_data: Customer savings transfer pair is unbalanced or mismatched.");
            }
        }

        // Pre-validate FinancialAccounts, InternalTransfers, ledger entries, DailyCashSessions & events before deletion.
        if (financialAccountEntities.GroupBy(a => a.Id).Any(g => g.Count() > 1)
            || financialAccountEntities.GroupBy(a => a.Code).Any(g => g.Count() > 1)
            || internalTransferEntities.GroupBy(t => t.Id).Any(g => g.Count() > 1)
            || internalTransferEntities.GroupBy(t => t.TransferNumber).Any(g => g.Count() > 1)
            || dailyCashSessionEntities.GroupBy(s => s.Id).Any(g => g.Count() > 1)
            || dailyCashSessionEntities.GroupBy(s => (s.BranchId, s.BusinessDate)).Any(g => g.Count() > 1))
        {
            return new ImportResultDto(false, new(), "invalid_backup_data: Backup contains duplicate cash/financial account records.");
        }

        var financialAccountIds = financialAccountEntities.Select(a => a.Id).ToHashSet();
        var internalTransferIds = internalTransferEntities.Select(t => t.Id).ToHashSet();
        var internalTransfersById = internalTransferEntities.ToDictionary(t => t.Id);
        var dailyCashSessionIds = dailyCashSessionEntities.Select(s => s.Id).ToHashSet();

        // Distinguish a pre-cash legacy 2.0 backup from an explicit restore with empty cash arrays:
        // block deleting existing cash history when all five cash collections were omitted (null).
        var allCashCollectionsOmitted = request.Backup.FinancialAccounts is null
            && request.Backup.InternalTransfers is null
            && request.Backup.FinancialAccountLedgerEntries is null
            && request.Backup.DailyCashSessions is null
            && request.Backup.DailyCashSessionEvents is null;
        if (allCashCollectionsOmitted)
        {
            var hasExistingCashData = await _db.Set<FinancialAccount>().IgnoreQueryFilters().AsNoTracking().AnyAsync(a => a.TenantId == tenantId, ct)
                || await _db.Set<InternalTransfer>().IgnoreQueryFilters().AsNoTracking().AnyAsync(t => t.TenantId == tenantId, ct)
                || await _db.Set<DailyCashSession>().IgnoreQueryFilters().AsNoTracking().AnyAsync(s => s.TenantId == tenantId, ct);
            if (hasExistingCashData)
            {
                return new ImportResultDto(
                    false,
                    new(),
                    "legacy_backup_missing_cash_data: Cannot overwrite existing financial accounts, transfers, or daily cash sessions with a backup that omits cash collections. Supply a cash-capable backup (or explicit empty arrays to intentionally clear cash history).");
            }
        }

        var allOpeningBalanceCollectionsOmitted = request.Backup.OpeningBalanceSessions is null
            && request.Backup.OpeningBalanceBatches is null
            && request.Backup.OpeningBalanceStagedLines is null
            && request.Backup.OpeningBalanceJournalEntries is null;
        if (allOpeningBalanceCollectionsOmitted)
        {
            var hasExistingObData = await _db.Set<OpeningBalanceMigrationSession>().IgnoreQueryFilters().AsNoTracking().AnyAsync(s => s.TenantId == tenantId, ct)
                || await _db.Set<OpeningBalanceJournalEntry>().IgnoreQueryFilters().AsNoTracking().AnyAsync(e => e.TenantId == tenantId, ct);
            if (hasExistingObData)
            {
                return new ImportResultDto(
                    false,
                    new(),
                    "legacy_backup_missing_opening_balance_data: Cannot overwrite existing opening-balance migration records with a backup that omits opening-balance collections.");
            }
        }

        if (obSessionEntities.Any(s => s.TenantId != tenantId)
            || obBatchEntities.Any(b => b.TenantId != tenantId)
            || obLineEntities.Any(l => l.TenantId != tenantId)
            || obJournalEntities.Any(j => j.TenantId != tenantId))
        {
            return new ImportResultDto(false, new(), "invalid_backup_tenant: Opening-balance records must belong to the target tenant.");
        }

        var obSessionIds = obSessionEntities.Select(s => s.Id).ToHashSet();
        var obBatchIds = obBatchEntities.Select(b => b.Id).ToHashSet();
        if (obSessionEntities.GroupBy(s => s.Id).Any(g => g.Count() > 1)
            || obSessionEntities.Count > 1
            || obBatchEntities.GroupBy(b => b.Id).Any(g => g.Count() > 1)
            || obLineEntities.GroupBy(l => l.Id).Any(g => g.Count() > 1))
        {
            return new ImportResultDto(false, new(), "invalid_backup_data: Backup contains duplicate opening-balance records.");
        }

        if (obSessionEntities.Any(s => !importedUserIds.Contains(s.CreatedByUserId)
                || (s.SignedOffByUserId.HasValue && !importedUserIds.Contains(s.SignedOffByUserId.Value)))
            || obBatchEntities.Any(b => !obSessionIds.Contains(b.SessionId)
                || !importedUserIds.Contains(b.SubmittedByUserId)
                || (b.PostedByUserId.HasValue && !importedUserIds.Contains(b.PostedByUserId.Value)))
            || obLineEntities.Any(l => !obBatchIds.Contains(l.BatchId))
            || obJournalEntities.Any(j => !obSessionIds.Contains(j.SessionId)
                || !obBatchIds.Contains(j.BatchId)
                || !importedUserIds.Contains(j.RecordedByUserId)
                || (j.BranchId.HasValue && !importedBranchIds.Contains(j.BranchId.Value))))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Opening-balance record references an invalid or cross-tenant record.");
        }

        if (obJournalEntities.Count > 0 && obJournalEntities.Sum(j => j.Debit) != obJournalEntities.Sum(j => j.Credit))
        {
            return new ImportResultDto(false, new(), "invalid_backup_data: Opening-balance journal entries are out of balance.");
        }

        // Verify per-batch journal coverage & amounts for every posted batch (zero-value batches may have 0 entries).
        var obBatchById = obBatchEntities.ToDictionary(b => b.Id);
        var obJournalByBatch = obJournalEntities.GroupBy(j => j.BatchId).ToDictionary(g => g.Key, g => g.ToList());
        foreach (var oj in obJournalEntities)
        {
            if (!obBatchById.TryGetValue(oj.BatchId, out var linkedBatch)
                || linkedBatch.Status != OpeningBalanceBatchStatus.Posted
                || !string.Equals(linkedBatch.Category, oj.Category, StringComparison.OrdinalIgnoreCase))
            {
                return new ImportResultDto(false, new(), "invalid_backup_data: Opening-balance journal entry references a non-posted or mismatched batch.");
            }
        }
        foreach (var batch in obBatchEntities.Where(b => b.Status == OpeningBalanceBatchStatus.Posted))
        {
            var entries = obJournalByBatch.GetValueOrDefault(batch.Id) ?? new List<OpeningBalanceJournalEntry>();
            if (batch.TotalAmount == 0m)
            {
                if (entries.Count > 0)
                    return new ImportResultDto(false, new(), "invalid_backup_data: Zero-value opening-balance batch must not have journal entries.");
                continue;
            }
            if (entries.Count == 0)
                return new ImportResultDto(false, new(), $"invalid_backup_data: Posted opening-balance batch '{batch.BatchNumber}' is missing journal entries.");

            var isAsset = OpeningBalanceCategory.IsAsset(batch.Category);
            var subEntries = entries.Where(e => e.AccountSide != OpeningBalanceAccountSide.Equity).ToList();
            var eqEntries = entries.Where(e => e.AccountSide == OpeningBalanceAccountSide.Equity).ToList();
            var subTotal = isAsset ? subEntries.Sum(e => e.Debit - e.Credit) : subEntries.Sum(e => e.Credit - e.Debit);
            var eqTotal = isAsset ? eqEntries.Sum(e => e.Credit - e.Debit) : eqEntries.Sum(e => e.Debit - e.Credit);
            if (subTotal != batch.TotalAmount || eqTotal != batch.TotalAmount || entries.Sum(e => e.Debit) != entries.Sum(e => e.Credit))
                return new ImportResultDto(false, new(), $"invalid_backup_data: Posted opening-balance batch '{batch.BatchNumber}' journal totals do not match batch amount.");
        }

        // Pre-validate InventoryCostPools and InventoryCostHistory before deletion.
        var importedPurchaseIdsForCost = purchaseDtos.Select(p => p.Id).ToHashSet();
        if (costPoolEntities.Any(p => p.TenantId != tenantId || !snapshotIds.Products.Contains(p.ProductId)
                || (p.ProductVariantId.HasValue && (!variantProductById.TryGetValue(p.ProductVariantId.Value, out var vProd) || vProd != p.ProductId)))
            || costPoolEntities.GroupBy(p => p.Id).Any(g => g.Count() > 1)
            || costPoolEntities.GroupBy(p => (p.ProductId, p.ProductVariantId)).Any(g => g.Count() > 1))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Inventory cost pool contains duplicate or cross-tenant records.");
        }
        if (costHistoryEntities.Any(h => h.TenantId != tenantId || !importedBranchIds.Contains(h.BranchId)
                || !snapshotIds.Products.Contains(h.ProductId)
                || (h.ProductVariantId.HasValue && (!variantProductById.TryGetValue(h.ProductVariantId.Value, out var hProd) || hProd != h.ProductId))
                || (h.PurchaseId.HasValue && !importedPurchaseIdsForCost.Contains(h.PurchaseId.Value)))
            || costHistoryEntities.GroupBy(h => h.Id).Any(g => g.Count() > 1))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Inventory cost history contains duplicate or cross-tenant records.");
        }

        var invoiceRangeEntities = new List<InvoiceNumberRange>(invoiceRangeDtos.Count);
        foreach (var r in invoiceRangeDtos)
        {
            try
            {
                invoiceRangeEntities.Add(InvoiceNumberRange.Rehydrate(
                    r.Id, r.TenantId, r.BranchId, r.DeviceId, r.SeriesKey, r.BranchCode,
                    r.FinancialYearLabel, r.RangeStart, r.RangeEnd, r.NextSeq, r.Status,
                    r.AllocatedByUserId, r.AllocatedAt, r.UpdatedAt));
            }
            catch (DomainValidationException ex)
            {
                return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
            }
        }

        var sequenceMaxByKey = sequenceDtos
            .GroupBy(s => (s.BranchId, s.SeriesKey))
            .ToDictionary(g => g.Key, g => g.Max(x => x.LastSeq));
        if (invoiceRangeEntities.Any(r =>
                !importedBranchIds.Contains(r.BranchId)
                || !importedUserIds.Contains(r.AllocatedByUserId)
                || !sequenceMaxByKey.TryGetValue((r.BranchId, r.SeriesKey), out var seqLast)
                || seqLast < r.RangeEnd)
            || invoiceRangeEntities.GroupBy(r => r.Id).Any(g => g.Count() > 1)
            || invoiceRangeEntities.GroupBy(r => (r.BranchId, r.SeriesKey, r.RangeStart)).Any(g => g.Count() > 1))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Invoice number ranges contain duplicate, invalid branch/user, or uncovered sequence high-water-mark references.");
        }

        var paymentVerificationEntities = new List<PaymentVerification>(paymentVerificationDtos.Count);
        foreach (var pv in paymentVerificationDtos)
        {
            try
            {
                paymentVerificationEntities.Add(PaymentVerification.Rehydrate(
                    pv.Id, pv.TenantId, pv.BranchId, pv.CustomerPaymentId, pv.SaleId, pv.PaymentMode,
                    pv.Amount, pv.ClearingAccountId, pv.SettlementAccountId, pv.PaymentReference,
                    pv.MaskedPayerDetails, pv.Status, pv.DeviceId, pv.OperationId, pv.RecordedByUserId,
                    pv.RecordedAt, pv.VerificationEvidence, pv.VerifiedAmount, pv.MismatchReason,
                    pv.VerifiedByUserId, pv.VerifiedAt, pv.SettlementTransferId, pv.ExceptionApprovalRequestId));
            }
            catch (DomainValidationException ex)
            {
                return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
            }
        }

        var importedSaleIdsForPv = saleDtos.Select(s => s.Id).ToHashSet();
        var importedCustPaymentsByIdForPv = custPaymentDtos.ToDictionary(cp => cp.Id);
        var importedTransfersByIdForPv = internalTransferDtos.ToDictionary(it => it.Id);
        var importedApprovalIdsForPv = approvalDtos.Select(a => a.Id).ToHashSet();
        var invalidPv = paymentVerificationEntities.Any(v =>
        {
            if (!importedBranchIds.Contains(v.BranchId)
                || !importedSaleIdsForPv.Contains(v.SaleId)
                || !importedCustPaymentsByIdForPv.TryGetValue(v.CustomerPaymentId, out var linkedPayment)
                || !financialAccountIds.Contains(v.ClearingAccountId)
                || (v.SettlementAccountId.HasValue && !financialAccountIds.Contains(v.SettlementAccountId.Value))
                || (v.SettlementTransferId.HasValue && !importedTransfersByIdForPv.ContainsKey(v.SettlementTransferId.Value))
                || (v.ExceptionApprovalRequestId.HasValue && !importedApprovalIdsForPv.Contains(v.ExceptionApprovalRequestId.Value))
                || !importedUserIds.Contains(v.RecordedByUserId)
                || (v.VerifiedByUserId.HasValue && !importedUserIds.Contains(v.VerifiedByUserId.Value)))
            {
                return true;
            }

            // Linked CustomerPayment consistency check.
            if (linkedPayment.SaleId != v.SaleId
                || linkedPayment.Amount != v.Amount
                || !string.Equals(linkedPayment.PaymentMode, v.PaymentMode, StringComparison.OrdinalIgnoreCase)
                || linkedPayment.PaymentAccountId != v.ClearingAccountId)
            {
                return true;
            }

            // Per-status lifecycle invariants.
            if (v.Status == PaymentVerificationStatus.PendingVerification)
            {
                if (v.SettlementAccountId.HasValue || v.SettlementTransferId.HasValue)
                    return true;
            }
            else if (v.Status == PaymentVerificationStatus.Verified)
            {
                if (!v.SettlementAccountId.HasValue
                    || !v.SettlementTransferId.HasValue
                    || !v.VerifiedByUserId.HasValue
                    || !v.VerifiedAt.HasValue
                    || v.VerifiedAmount != v.Amount
                    || string.IsNullOrWhiteSpace(v.VerificationEvidence))
                {
                    return true;
                }

                var tx = importedTransfersByIdForPv[v.SettlementTransferId.Value];
                if (tx.FromAccountId != v.ClearingAccountId
                    || tx.ToAccountId != v.SettlementAccountId.Value
                    || tx.Amount != v.Amount
                    || tx.ReversalOfTransferId.HasValue)
                {
                    return true;
                }
            }
            else if (v.Status is PaymentVerificationStatus.Mismatch or PaymentVerificationStatus.Reversed)
            {
                if (!v.ExceptionApprovalRequestId.HasValue
                    || !v.VerifiedByUserId.HasValue
                    || !v.VerifiedAt.HasValue
                    || string.IsNullOrWhiteSpace(v.MismatchReason)
                    || string.IsNullOrWhiteSpace(v.VerificationEvidence))
                {
                    return true;
                }
            }

            return false;
        });
        if (invalidPv
            || paymentVerificationEntities.GroupBy(v => v.Id).Any(g => g.Count() > 1)
            || paymentVerificationEntities.GroupBy(v => v.CustomerPaymentId).Any(g => g.Count() > 1))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Payment verifications contain duplicate, inconsistent, or invalid references.");
        }

        if (request.Backup.FinancialAccounts is not null)
        {
            var missingPaymentAccountRef =
                custPaymentDtos.Any(cp => cp.PaymentAccountId.HasValue && !financialAccountIds.Contains(cp.PaymentAccountId.Value))
                || custAccountPaymentDtos.Any(cap => cap.PaymentAccountId.HasValue && !financialAccountIds.Contains(cap.PaymentAccountId.Value))
                || liabilityPaymentDtos.Any(lp => lp.PaymentAccountId.HasValue && !financialAccountIds.Contains(lp.PaymentAccountId.Value));
            if (missingPaymentAccountRef)
            {
                return new ImportResultDto(false, new(), "invalid_backup_reference: One or more payments reference a missing financial account ID.");
            }
        }

        if (financialAccountEntities.Any(a =>
                !importedUserIds.Contains(a.CreatedByUserId)
                || (a.BranchId.HasValue && !importedBranchIds.Contains(a.BranchId.Value))
                || (a.OwnerUserId.HasValue && !importedUserIds.Contains(a.OwnerUserId.Value))))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Financial account references an invalid or cross-tenant user or branch.");
        }

        foreach (var t in internalTransferEntities)
        {
            if (!financialAccountIds.Contains(t.FromAccountId)
                || !financialAccountIds.Contains(t.ToAccountId)
                || !importedUserIds.Contains(t.RecordedByUserId)
                || (t.FromBranchId.HasValue && !importedBranchIds.Contains(t.FromBranchId.Value))
                || (t.ToBranchId.HasValue && !importedBranchIds.Contains(t.ToBranchId.Value)))
            {
                return new ImportResultDto(false, new(), "invalid_backup_reference: Internal transfer references an invalid or cross-tenant account, branch, or user.");
            }

            if (t.ReversalOfTransferId.HasValue)
            {
                if (!internalTransfersById.TryGetValue(t.ReversalOfTransferId.Value, out var orig)
                    || orig.ReversalOfTransferId.HasValue
                    || t.Amount != orig.Amount
                    || t.FromAccountId != orig.ToAccountId
                    || t.ToAccountId != orig.FromAccountId
                    || t.FromBranchId != orig.ToBranchId
                    || t.ToBranchId != orig.FromBranchId
                    || t.TransferDate < orig.TransferDate)
                {
                    return new ImportResultDto(false, new(), "invalid_backup_data: Internal transfer reversal does not match its original transfer.");
                }
            }
        }

        if (financialAccountLedgerEntities.Any(e =>
                !financialAccountIds.Contains(e.AccountId)
                || !importedUserIds.Contains(e.RecordedByUserId)
                || (e.BranchId.HasValue && !importedBranchIds.Contains(e.BranchId.Value))
                || (e.TransferId.HasValue && !internalTransferIds.Contains(e.TransferId.Value))))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Financial account ledger entry references an invalid or cross-tenant record.");
        }

        var ledgerByTransferId = financialAccountLedgerEntities
            .Where(e => e.TransferId.HasValue)
            .GroupBy(e => e.TransferId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());

        foreach (var t in internalTransferEntities)
        {
            if (!ledgerByTransferId.TryGetValue(t.Id, out var pair) || pair.Count != 2)
            {
                return new ImportResultDto(false, new(), "invalid_backup_data: Every internal transfer must have an exact 2-entry balanced ledger pair.");
            }

            var expectedOutType = t.ReversalOfTransferId.HasValue
                ? FinancialAccountLedgerEntryType.TransferReversalOut
                : FinancialAccountLedgerEntryType.TransferOut;
            var expectedInType = t.ReversalOfTransferId.HasValue
                ? FinancialAccountLedgerEntryType.TransferReversalIn
                : FinancialAccountLedgerEntryType.TransferIn;

            var outRow = pair.SingleOrDefault(e => e.EntryType == expectedOutType);
            var inRow = pair.SingleOrDefault(e => e.EntryType == expectedInType);
            if (outRow is null || inRow is null
                || outRow.AccountId != t.FromAccountId || outRow.BranchId != t.FromBranchId
                || inRow.AccountId != t.ToAccountId || inRow.BranchId != t.ToBranchId
                || outRow.Credit != t.Amount || outRow.Debit != 0m
                || inRow.Debit != t.Amount || inRow.Credit != 0m
                || outRow.EntryDate != t.TransferDate || inRow.EntryDate != t.TransferDate)
            {
                return new ImportResultDto(false, new(), "invalid_backup_data: Internal transfer ledger entries do not match transfer accounts, direction, date, or amount.");
            }
        }

        if (dailyCashSessionEntities.Any(s =>
                !importedBranchIds.Contains(s.BranchId)
                || !importedUserIds.Contains(s.OpenedByUserId)
                || (s.SubmittedByUserId.HasValue && !importedUserIds.Contains(s.SubmittedByUserId.Value))
                || (s.ApprovedByUserId.HasValue && !importedUserIds.Contains(s.ApprovedByUserId.Value))
                || (s.LastReopenedByUserId.HasValue && !importedUserIds.Contains(s.LastReopenedByUserId.Value))))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Daily cash session references an invalid or cross-tenant branch or user.");
        }

        if (dailyCashSessionEventEntities.Any(e =>
                !dailyCashSessionIds.Contains(e.SessionId)
                || !importedBranchIds.Contains(e.BranchId)
                || !importedUserIds.Contains(e.ActorUserId)))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Daily cash session event references an invalid or cross-tenant session, branch, or user.");
        }

        var savingsLedgerByAccount = savingsLedgerEntities.GroupBy(e => e.SavingsAccountId);
        foreach (var grp in savingsLedgerByAccount)
        {
            var balance = grp.Sum(e => e.Credit - e.Debit);
            if (balance < 0m)
                return new ImportResultDto(false, new(), "invalid_backup_data: Customer savings ledger results in a negative liability balance.");
        }

        // Strict 1:1 pairing between savings UdhaarSettlement debits and customer-ledger SavingsSettlement credits.
        var savingsSettlementDebits = savingsLedgerEntities
            .Where(e => e.EntryType == SavingsLedgerEntryType.UdhaarSettlement)
            .ToDictionary(e => e.Id);
        var customerSettlementCredits = custLedgerDtos
            .Where(cl => string.Equals(cl.EntryType, CustomerLedgerEntryType.SavingsSettlement, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var matchedSettlementIds = new HashSet<Guid>();
        foreach (var cl in customerSettlementCredits)
        {
            if (!Guid.TryParse(cl.RefId, out var settlementEntryId)
                || !savingsSettlementDebits.TryGetValue(settlementEntryId, out var debitEntry)
                || !matchedSettlementIds.Add(settlementEntryId)
                || cl.CustomerId != debitEntry.CustomerId
                || cl.BranchId != debitEntry.BranchId
                || cl.EntryDate != debitEntry.EntryDate
                || cl.Debit != 0m
                || cl.Credit != debitEntry.Debit)
            {
                return new ImportResultDto(false, new(), "invalid_backup_data: Customer ledger SavingsSettlement credit does not match a unique savings UdhaarSettlement debit.");
            }
        }
        if (matchedSettlementIds.Count != savingsSettlementDebits.Count)
        {
            return new ImportResultDto(false, new(), "invalid_backup_data: Savings UdhaarSettlement debit is missing its matching customer ledger SavingsSettlement credit.");
        }

        // Reject values with more than 2 decimal places before sum checks so numeric(18,2) rounding
        // cannot push stored totals above the source payment or target sale balances.
        if (custAccountPaymentDtos.Any(p => decimal.Round(p.Amount, 2) != p.Amount || p.Amount > CustomerAccountPayment.MaxAmount)
            || custPaymentAllocationDtos.Any(a => decimal.Round(a.Amount, 2) != a.Amount || a.Amount > CustomerAccountPayment.MaxAmount)
            || custPaymentAllocationReversalDtos.Any(r => decimal.Round(r.Amount, 2) != r.Amount || r.Amount > CustomerAccountPayment.MaxAmount))
        {
            return new ImportResultDto(false, new(), "invalid_backup_data: Customer payment amounts must have at most 2 decimal places and fit numeric(18,2).");
        }

        if (custAccountPaymentDtos.Any(p =>
                !importedCustomerIds.Contains(p.CustomerId)
                || !importedBranchIds.Contains(p.BranchId)))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Customer account payment references a record outside the restored tenant.");
        }

        var custAccountPaymentsById = custAccountPaymentDtos.ToDictionary(p => p.Id);
        var custPaymentAllocationsById = custPaymentAllocationDtos.ToDictionary(a => a.Id);
        var salesByIdForBackup = saleDtos.GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.First());
        var udhaariByIdForBackup = customerUdhaariDtos.GroupBy(u => u.Id).ToDictionary(g => g.Key, g => g.First());
        var reversedUdhaariIdsForBackup = customerUdhaariReversalDtos.Select(r => r.CustomerUdhaariId).ToHashSet();

        if (customerUdhaariDtos.Any(u =>
                !importedCustomerIds.Contains(u.CustomerId)
                || !importedBranchIds.Contains(u.BranchId)
                || !importedUserIds.Contains(u.CreatedBy)
                || (u.PaymentAccountId.HasValue && !financialAccountDtos.Any(fa => fa.Id == u.PaymentAccountId.Value))
                || (u.ApprovalRequestId.HasValue && !approvalDtos.Any(ar => ar.Id == u.ApprovalRequestId.Value))))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Customer udhaari references an invalid or cross-tenant record.");
        }

        if (customerUdhaariReversalDtos.GroupBy(r => r.CustomerUdhaariId).Any(g => g.Count() > 1)
            || customerUdhaariReversalDtos.Any(r =>
                !udhaariByIdForBackup.TryGetValue(r.CustomerUdhaariId, out var origUdhaari)
                || origUdhaari.CustomerId != r.CustomerId
                || origUdhaari.BranchId != r.BranchId
                || origUdhaari.Amount != r.Amount
                || !importedUserIds.Contains(r.ReversedBy)
                || (origUdhaari.UdhaariType == CustomerUdhaariType.CashGiven
                    ? r.PaymentAccountId != origUdhaari.PaymentAccountId
                    : r.PaymentAccountId.HasValue)))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Customer udhaari reversal does not match its original udhaari entry.");
        }

        if (custPaymentAllocationDtos.Any(a =>
                !importedCustomerIds.Contains(a.CustomerId)
                || !custAccountPaymentsById.TryGetValue(a.CustomerAccountPaymentId, out var acctPay)
                || acctPay.CustomerId != a.CustomerId
                || acctPay.BranchId != a.SourceBranchId
                || !importedBranchIds.Contains(a.SourceBranchId)
                || !importedBranchIds.Contains(a.TargetBranchId)
                || a.SaleId.HasValue == a.CustomerUdhaariId.HasValue
                || (a.SaleId.HasValue && (
                    !salesByIdForBackup.TryGetValue(a.SaleId.Value, out var allocSale)
                    || allocSale.CustomerId != a.CustomerId
                    || allocSale.BranchId != a.TargetBranchId))
                || (a.CustomerUdhaariId.HasValue && (
                    !udhaariByIdForBackup.TryGetValue(a.CustomerUdhaariId.Value, out var allocUdhaari)
                    || allocUdhaari.CustomerId != a.CustomerId
                    || allocUdhaari.BranchId != a.TargetBranchId))))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Customer payment allocation references an invalid or cross-tenant record.");
        }

        if (custPaymentAllocationReversalDtos.Any(r =>
                !custPaymentAllocationsById.TryGetValue(r.CustomerPaymentAllocationId, out var origAlloc)
                || origAlloc.CustomerId != r.CustomerId
                || origAlloc.CustomerAccountPaymentId != r.CustomerAccountPaymentId
                || origAlloc.SaleId != r.SaleId
                || origAlloc.CustomerUdhaariId != r.CustomerUdhaariId
                || origAlloc.SourceBranchId != r.SourceBranchId
                || origAlloc.TargetBranchId != r.TargetBranchId
                || origAlloc.Amount != r.Amount))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Customer payment allocation reversal does not match its original allocation.");
        }

        if (paymentReminderDtos.Any(pr =>
                !importedCustomerIds.Contains(pr.CustomerId)
                || !importedUserIds.Contains(pr.SentByUserId)
                || (pr.SaleId.HasValue && pr.CustomerUdhaariId.HasValue)
                || (pr.BranchId.HasValue && !importedBranchIds.Contains(pr.BranchId.Value))
                || (pr.SaleId.HasValue && (!salesByIdForBackup.TryGetValue(pr.SaleId.Value, out var prSale) || prSale.CustomerId != pr.CustomerId))
                || (pr.CustomerUdhaariId.HasValue && (!udhaariByIdForBackup.TryGetValue(pr.CustomerUdhaariId.Value, out var prUdhaari) || prUdhaari.CustomerId != pr.CustomerId))))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Payment reminder references an invalid or cross-tenant record.");
        }

        if (custLedgerDtos.Any(cl =>
                cl.CustomerUdhaariId.HasValue && (
                    !udhaariByIdForBackup.TryGetValue(cl.CustomerUdhaariId.Value, out var clUdhaari)
                    || clUdhaari.CustomerId != cl.CustomerId
                    || clUdhaari.BranchId != cl.BranchId)))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Customer ledger entry references an invalid or mismatched customer udhaari record.");
        }

        // Require exact 1:1 matching ManualUdhaari debit and ManualUdhaariReversal credit rows.
        var manualUdhaariLedgerDebits = custLedgerDtos
            .Where(cl => string.Equals(cl.EntryType, CustomerLedgerEntryType.ManualUdhaari, StringComparison.Ordinal))
            .ToList();
        if (manualUdhaariLedgerDebits.Count != customerUdhaariDtos.Count)
        {
            return new ImportResultDto(false, new(), "invalid_backup_data: Customer ledger ManualUdhaari debit count does not match customer_udhaari rows.");
        }
        var matchedUdhaariDebitIds = new HashSet<Guid>();
        foreach (var cl in manualUdhaariLedgerDebits)
        {
            if (!cl.CustomerUdhaariId.HasValue
                || cl.SaleId.HasValue
                || !udhaariByIdForBackup.TryGetValue(cl.CustomerUdhaariId.Value, out var udh)
                || !matchedUdhaariDebitIds.Add(udh.Id)
                || cl.CustomerId != udh.CustomerId
                || cl.BranchId != udh.BranchId
                || cl.EntryDate != udh.EntryDate
                || cl.Debit != udh.Amount
                || cl.Credit != 0m)
            {
                return new ImportResultDto(false, new(), "invalid_backup_data: Customer ledger ManualUdhaari debit does not match a unique customer_udhaari entry.");
            }
        }

        var udhaariReversalsByIdForBackup = customerUdhaariReversalDtos.ToDictionary(r => r.Id);
        var manualUdhaariLedgerCredits = custLedgerDtos
            .Where(cl => string.Equals(cl.EntryType, CustomerLedgerEntryType.ManualUdhaariReversal, StringComparison.Ordinal))
            .ToList();
        if (manualUdhaariLedgerCredits.Count != customerUdhaariReversalDtos.Count)
        {
            return new ImportResultDto(false, new(), "invalid_backup_data: Customer ledger ManualUdhaariReversal credit count does not match customer_udhaari_reversals rows.");
        }
        var matchedUdhaariReversalIds = new HashSet<Guid>();
        foreach (var cl in manualUdhaariLedgerCredits)
        {
            if (!cl.CustomerUdhaariId.HasValue
                || cl.SaleId.HasValue
                || !Guid.TryParse(cl.RefId, out var revId)
                || !udhaariReversalsByIdForBackup.TryGetValue(revId, out var rev)
                || !matchedUdhaariReversalIds.Add(rev.Id)
                || cl.CustomerUdhaariId.Value != rev.CustomerUdhaariId
                || cl.CustomerId != rev.CustomerId
                || cl.BranchId != rev.BranchId
                || cl.EntryDate != rev.ReversalDate
                || cl.Debit != 0m
                || cl.Credit != rev.Amount)
            {
                return new ImportResultDto(false, new(), "invalid_backup_data: Customer ledger ManualUdhaariReversal credit does not match a unique customer_udhaari_reversals entry.");
            }
        }

        // Require exact 1:1 financial account ledger postings for CashGiven udhaari and reversals.
        var cashGivenUdhaari = customerUdhaariDtos
            .Where(u => u.UdhaariType == CustomerUdhaariType.CashGiven)
            .ToDictionary(u => u.Id);
        var cashUdhaariAccountEntries = financialAccountLedgerDtos
            .Where(fl => string.Equals(fl.RefType, "CustomerUdhaari", StringComparison.Ordinal))
            .ToList();
        if (cashUdhaariAccountEntries.Count != cashGivenUdhaari.Count)
        {
            return new ImportResultDto(false, new(), "invalid_backup_data: Financial account CustomerUdhaari ledger count does not match CashGiven udhaari rows.");
        }
        var matchedCashUdhaariIds = new HashSet<Guid>();
        foreach (var fl in cashUdhaariAccountEntries)
        {
            if (!Guid.TryParse(fl.RefId, out var udhId)
                || !cashGivenUdhaari.TryGetValue(udhId, out var udh)
                || !matchedCashUdhaariIds.Add(udh.Id)
                || fl.EntryType != FinancialAccountLedgerEntryType.PaymentOut
                || fl.AccountId != udh.PaymentAccountId
                || fl.BranchId != udh.BranchId
                || fl.EntryDate != udh.EntryDate
                || fl.Debit != 0m
                || fl.Credit != udh.Amount)
            {
                return new ImportResultDto(false, new(), "invalid_backup_data: Financial account CustomerUdhaari entry does not match a unique CashGiven udhaari row.");
            }
        }

        var cashGivenReversals = customerUdhaariReversalDtos
            .Where(r => cashGivenUdhaari.ContainsKey(r.CustomerUdhaariId))
            .ToDictionary(r => r.Id);
        var cashUdhaariRevAccountEntries = financialAccountLedgerDtos
            .Where(fl => string.Equals(fl.RefType, "CustomerUdhaariReversal", StringComparison.Ordinal))
            .ToList();
        if (cashUdhaariRevAccountEntries.Count != cashGivenReversals.Count)
        {
            return new ImportResultDto(false, new(), "invalid_backup_data: Financial account CustomerUdhaariReversal ledger count does not match CashGiven reversal rows.");
        }
        var matchedCashUdhaariRevIds = new HashSet<Guid>();
        foreach (var fl in cashUdhaariRevAccountEntries)
        {
            if (!Guid.TryParse(fl.RefId, out var revId)
                || !cashGivenReversals.TryGetValue(revId, out var rev)
                || !matchedCashUdhaariRevIds.Add(rev.Id)
                || fl.EntryType != FinancialAccountLedgerEntryType.PaymentIn
                || fl.AccountId != rev.PaymentAccountId
                || fl.BranchId != rev.BranchId
                || fl.EntryDate != rev.ReversalDate
                || fl.Debit != rev.Amount
                || fl.Credit != 0m)
            {
                return new ImportResultDto(false, new(), "invalid_backup_data: Financial account CustomerUdhaariReversal entry does not match a unique CashGiven reversal row.");
            }
        }

        var reversedAllocIdsForBackup = custPaymentAllocationReversalDtos
            .Select(r => r.CustomerPaymentAllocationId)
            .ToHashSet();

        // Check active (unreversed) net allocations per payment against source payment amount without overflow.
        foreach (var group in custPaymentAllocationDtos
                     .Where(a => !reversedAllocIdsForBackup.Contains(a.Id))
                     .GroupBy(a => a.CustomerAccountPaymentId))
        {
            var limit = custAccountPaymentsById[group.Key].Amount;
            decimal running = 0m;
            foreach (var alloc in group)
            {
                if (alloc.Amount > limit - running)
                {
                    return new ImportResultDto(false, new(), "invalid_backup_data: Customer payment allocations exceed the source account payment amount.");
                }
                running += alloc.Amount;
            }
        }

        foreach (var group in custPaymentAllocationDtos.Where(a => a.SaleId.HasValue).GroupBy(a => a.SaleId!.Value))
        {
            var limit = salesByIdForBackup[group.Key].AmountPaid;
            decimal running = 0m;
            foreach (var alloc in group)
            {
                if (alloc.Amount > limit - running)
                {
                    return new ImportResultDto(false, new(), "invalid_backup_data: Customer payment allocations exceed the target sale amount paid.");
                }
                running += alloc.Amount;
            }
        }

        foreach (var group in custPaymentAllocationDtos
                     .Where(a => a.CustomerUdhaariId.HasValue && !reversedAllocIdsForBackup.Contains(a.Id))
                     .GroupBy(a => a.CustomerUdhaariId!.Value))
        {
            if (reversedUdhaariIdsForBackup.Contains(group.Key))
            {
                return new ImportResultDto(false, new(), "invalid_backup_data: Reversed udhaari cannot have active unreversed payment allocations.");
            }
            var limit = udhaariByIdForBackup[group.Key].Amount;
            decimal running = 0m;
            foreach (var alloc in group)
            {
                if (alloc.Amount > limit - running)
                {
                    return new ImportResultDto(false, new(), "invalid_backup_data: Customer payment allocations exceed the target udhaari amount.");
                }
                running += alloc.Amount;
            }
        }

        if (transferReceiptDtos.Any(r =>
                !snapshotIds.Transfers.Contains(r.TransferId)
                || !importedBranchIds.Contains(r.BranchId)))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Transfer receipt references a record outside the restored tenant.");
        }

        if (transferDiscrepancyDtos.Any(d =>
                !snapshotIds.Transfers.Contains(d.TransferId)
                || !importedBranchIds.Contains(d.FromBranchId)
                || !importedBranchIds.Contains(d.ToBranchId)
                || !snapshotIds.Products.Contains(d.ProductId)
                || (d.TransferReceiptId.HasValue && !snapshotIds.TransferReceipts.Contains(d.TransferReceiptId.Value))))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Transfer discrepancy references a record outside the restored tenant.");
        }

        var importedStockCountSessionIds = stockCountSessionDtos.Select(s => s.Id).ToHashSet();
        if (stockCountSessionDtos.Any(s => !importedBranchIds.Contains(s.BranchId)))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Stock count session references a branch outside the restored tenant.");
        }

        if (stockCountLineDtos.Any(l =>
                !importedStockCountSessionIds.Contains(l.SessionId)
                || !snapshotIds.Products.Contains(l.ProductId)))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Stock count line references a record outside the restored tenant.");
        }

        if ((request.Backup.LocationTypes is not null && branchDtos.Any(b => b.LocationTypeId.HasValue && !importedLocationTypeIds.Contains(b.LocationTypeId.Value)))
            || settingDtos.Any(s => s.BranchId.HasValue && !importedBranchIds.Contains(s.BranchId.Value))
            || rolePermissionDtos.Any(rp => !importedRoleIds.Contains(rp.RoleId))
            || userBranchDtos.Any(ub => !importedUserIds.Contains(ub.UserId) || !importedBranchIds.Contains(ub.BranchId))
            || userRoleDtos.Any(ura => !importedUserIds.Contains(ura.UserId)
                                    || !importedRoleIds.Contains(ura.RoleId)
                                    || (ura.BranchId.HasValue && !importedBranchIds.Contains(ura.BranchId.Value)))
            || approvalDtos.Any(ar => (ar.BranchId.HasValue && !importedBranchIds.Contains(ar.BranchId.Value))
                                   || !importedUserIds.Contains(ar.RequesterUserId)
                                   || (ar.ApproverUserId.HasValue && !importedUserIds.Contains(ar.ApproverUserId.Value)))
            || approvalThresholdDtos.Any(at => !importedUserIds.Contains(at.UpdatedByUserId)
                                            || (at.WorkerUserId.HasValue && !importedUserIds.Contains(at.WorkerUserId.Value)))
            || purchaseInvoiceDtos.Any(pi => !importedBranchIds.Contains(pi.BranchId)
                                            || (pi.ReclassifiedByUserId.HasValue && !importedUserIds.Contains(pi.ReclassifiedByUserId.Value))
                                            || (pi.DuplicateOverrideByUserId.HasValue && !importedUserIds.Contains(pi.DuplicateOverrideByUserId.Value)))
            || purchaseDtos.Any(p => p.ReclassifiedByUserId.HasValue && !importedUserIds.Contains(p.ReclassifiedByUserId.Value))
            || deviceDtos.Any(d => !importedUserIds.Contains(d.RequestedByUserId)
                                || (d.ApprovedByUserId.HasValue && !importedUserIds.Contains(d.ApprovedByUserId.Value))
                                || (d.RevokedByUserId.HasValue && !importedUserIds.Contains(d.RevokedByUserId.Value)))
            || encryptionKeyDtos.Any(k => !importedUserIds.Contains(k.CreatedByUserId)
                                || (k.RotatedByUserId.HasValue && !importedUserIds.Contains(k.RotatedByUserId.Value))
                                || (k.RevokedByUserId.HasValue && !importedUserIds.Contains(k.RevokedByUserId.Value)))
            || orderedDocumentAttachments.Any(d =>
                                   (d.BranchId.HasValue && !importedBranchIds.Contains(d.BranchId.Value))
                                || !importedUserIds.Contains(d.UploadedByUserId)
                                || (d.RemovedByUserId.HasValue && !importedUserIds.Contains(d.RemovedByUserId.Value)))
            || diagDtos.Any(dr => (dr.BranchId.HasValue && !importedBranchIds.Contains(dr.BranchId.Value))
                               || (dr.UserId.HasValue && !importedUserIds.Contains(dr.UserId.Value)))
            || idempotencyKeyDtos.Any(ik => !importedUserIds.Contains(ik.UserId)))
        {
            return new ImportResultDto(false, new(), "cross_tenant_restore_not_allowed: Backup references entities outside the restored tenant.");
        }

        var importedExpenseCategoryIds = expenseCategoryDtos.Select(ec => ec.Id).ToHashSet();
        if (expenseDtos.Any(e => e.CategoryId.HasValue
                && request.Backup.ExpenseCategories is not null
                && !importedExpenseCategoryIds.Contains(e.CategoryId.Value)))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Expense references a category outside the restored tenant.");
        }

        var importedApprovalIds = approvalDtos.Select(a => a.Id).ToHashSet();
        if (expenseDtos.Any(e => e.ApprovalRequestId.HasValue && !importedApprovalIds.Contains(e.ApprovalRequestId.Value))
            || supplierTxnDtos.Any(st => st.ApprovalRequestId.HasValue && !importedApprovalIds.Contains(st.ApprovalRequestId.Value))
            || purchaseInvoiceDtos.Any(pi => pi.SupplierPaymentApprovalRequestId.HasValue && !importedApprovalIds.Contains(pi.SupplierPaymentApprovalRequestId.Value))
            || purchaseDtos.Any(p => p.SupplierPaymentApprovalRequestId.HasValue && !importedApprovalIds.Contains(p.SupplierPaymentApprovalRequestId.Value)))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Record references an approval request outside the restored tenant.");
        }

        if (expenseDtos.Where(e => e.ApprovalRequestId.HasValue).GroupBy(e => e.ApprovalRequestId!.Value).Any(g => g.Count() > 1)
            || supplierTxnDtos.Where(st => st.ApprovalRequestId.HasValue).GroupBy(st => st.ApprovalRequestId!.Value).Any(g => g.Count() > 1)
            || purchaseInvoiceDtos.Where(pi => pi.SupplierPaymentApprovalRequestId.HasValue).GroupBy(pi => pi.SupplierPaymentApprovalRequestId!.Value).Any(g => g.Count() > 1)
            || purchaseDtos.Where(p => p.SupplierPaymentApprovalRequestId.HasValue).GroupBy(p => p.SupplierPaymentApprovalRequestId!.Value).Any(g => g.Count() > 1))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Multiple records reference the same approval request within a table.");
        }

        var importedPurchaseInvoiceIds = purchaseInvoiceDtos.Select(pi => pi.Id).ToHashSet();
        var importedExtractionDraftIds = purchaseExtractionDraftDtos.Select(d => d.Id).ToHashSet();
        var importedDocumentAttachmentIds = orderedDocumentAttachments.Select(d => d.Id).ToHashSet();
        if (purchaseExtractionDraftDtos.Any(d =>
                !importedBranchIds.Contains(d.BranchId)
                || !importedDocumentAttachmentIds.Contains(d.SourceAttachmentId)))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Purchase extraction draft references a branch or source document attachment outside the restored tenant.");
        }
        if (purchaseInvoiceDtos.Any(pi =>
                (pi.SourceExtractionDraftId.HasValue && !importedExtractionDraftIds.Contains(pi.SourceExtractionDraftId.Value))
                || (pi.SourceAttachmentId.HasValue && !importedDocumentAttachmentIds.Contains(pi.SourceAttachmentId.Value))))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Purchase invoice references an extraction draft or source attachment outside the restored tenant.");
        }
        if (hasExplicitPurchaseInvoices
            && purchaseDtos.Any(p => p.PurchaseInvoiceId.HasValue && !importedPurchaseInvoiceIds.Contains(p.PurchaseInvoiceId.Value)))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Purchase line references a purchase invoice outside the restored tenant.");
        }
        if (purchaseInvoiceDtos.Any(pi =>
                pi.ReclassificationReason is not null
                && (pi.ReclassificationReason.Trim().Length > 500 || pi.ReclassificationReason.Contains('\0'))))
        {
            return new ImportResultDto(false, new(), "invalid_reclassification_reason: Purchase invoice reclassification reason must not exceed 500 characters or contain NUL characters.");
        }
        if (purchaseInvoiceDtos.Any(pi =>
                pi.DuplicateOverrideReason is not null
                && (pi.DuplicateOverrideReason.Trim().Length > 500 || pi.DuplicateOverrideReason.Contains('\0'))))
        {
            return new ImportResultDto(false, new(), "invalid_duplicate_override_reason: Purchase invoice duplicate override reason must not exceed 500 characters or contain NUL characters.");
        }

        if (purchaseDtos.Any(p =>
                p.ReclassificationReason is not null
                && (p.ReclassificationReason.Trim().Length > 500 || p.ReclassificationReason.Contains('\0'))))
        {
            return new ImportResultDto(false, new(), "invalid_reclassification_reason: Purchase reclassification reason must not exceed 500 characters or contain NUL characters.");
        }

        if (purchaseDtos.Any(p => p.SupplierInvoiceNo is not null && p.SupplierInvoiceNo.Contains('\0')))
        {
            return new ImportResultDto(false, new(), "invalid_supplier_invoice_no: Purchase supplier invoice number must not contain NUL characters.");
        }

        if (orderedDocumentAttachments.Any(d => d.OwnerType switch
            {
                DocumentOwnerType.Purchase => !importedPurchaseInvoiceIds.Contains(d.OwnerId) && !snapshotIds.Purchases.Contains(d.OwnerId),
                DocumentOwnerType.PurchaseExtractionDraft => !importedExtractionDraftIds.Contains(d.OwnerId),
                DocumentOwnerType.Expense => !snapshotIds.Expenses.Contains(d.OwnerId),
                DocumentOwnerType.SaleInvoice => !snapshotIds.Sales.Contains(d.OwnerId),
                DocumentOwnerType.SupplierReturn => !snapshotIds.SupplierReturns.Contains(d.OwnerId),
                DocumentOwnerType.CreditNote => !snapshotIds.CreditNotes.Contains(d.OwnerId),
                DocumentOwnerType.DebitNote => !snapshotIds.DebitNotes.Contains(d.OwnerId),
                DocumentOwnerType.DeliveryChallan => !snapshotIds.DeliveryChallans.Contains(d.OwnerId),
                DocumentOwnerType.PaymentReceipt => !snapshotIds.PaymentReceipts.Contains(d.OwnerId),
                DocumentOwnerType.Report => false,
                _ => true
            }))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Document attachment references an owner record outside the restored tenant.");
        }

        if (creditNoteDtos.Any(cn =>
                !importedBranchIds.Contains(cn.BranchId)
                || (cn.OriginalSaleId.HasValue && !snapshotIds.Sales.Contains(cn.OriginalSaleId.Value))
                || (cn.CustomerId.HasValue && !snapshotIds.Customers.Contains(cn.CustomerId.Value))
                || (cn.NoBillApprovalRequestId.HasValue && !importedApprovalIds.Contains(cn.NoBillApprovalRequestId.Value)))
            || creditNoteDtos.Where(cn => cn.NoBillApprovalRequestId.HasValue).GroupBy(cn => cn.NoBillApprovalRequestId!.Value).Any(g => g.Count() > 1)
            || creditNoteItemDtos.Any(i =>
                !snapshotIds.CreditNotes.Contains(i.CreditNoteId)
                || (i.ProductId.HasValue && !snapshotIds.Products.Contains(i.ProductId.Value))))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Credit notes reference missing branch, sale, customer, approval request, or product records.");
        }

        if (debitNoteDtos.Any(dn =>
                !importedBranchIds.Contains(dn.BranchId)
                || !snapshotIds.SupplierReturns.Contains(dn.SupplierReturnId)
                || (dn.PurchaseId.HasValue && !snapshotIds.Purchases.Contains(dn.PurchaseId.Value))
                || !supplierDtos.Any(s => s.Id == dn.SupplierId))
            || debitNoteItemDtos.Any(i =>
                !snapshotIds.DebitNotes.Contains(i.DebitNoteId)
                || (i.ProductId.HasValue && !snapshotIds.Products.Contains(i.ProductId.Value))))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Debit notes reference missing branch, supplier return, purchase, supplier, or product records.");
        }

        if (deliveryChallanDtos.Any(dc =>
                !importedBranchIds.Contains(dc.BranchId)
                || (dc.CustomerId.HasValue && !snapshotIds.Customers.Contains(dc.CustomerId.Value))
                || (dc.ConvertedSaleId.HasValue && !snapshotIds.Sales.Contains(dc.ConvertedSaleId.Value)))
            || deliveryChallanItemDtos.Any(i =>
                !snapshotIds.DeliveryChallans.Contains(i.DeliveryChallanId)
                || (i.ProductId.HasValue && !snapshotIds.Products.Contains(i.ProductId.Value))))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Delivery challans reference missing branch, customer, sale, or product records.");
        }

        if (paymentReceiptDtos.Any(pr =>
                !importedBranchIds.Contains(pr.BranchId)
                || (pr.CustomerPaymentId.HasValue == pr.CustomerAccountPaymentId.HasValue)
                || (pr.CustomerPaymentId.HasValue && !snapshotIds.CustomerPayments.Contains(pr.CustomerPaymentId.Value))
                || (pr.CustomerAccountPaymentId.HasValue && !snapshotIds.CustomerAccountPayments.Contains(pr.CustomerAccountPaymentId.Value))
                || (pr.SaleId.HasValue && !snapshotIds.Sales.Contains(pr.SaleId.Value))
                || (pr.CustomerId.HasValue && !snapshotIds.Customers.Contains(pr.CustomerId.Value))))
        {
            return new ImportResultDto(false, new(), "invalid_backup_reference: Payment receipts reference missing or invalid branch, payment, sale, or customer records.");
        }

        var settingEntitiesToRestore = new List<Setting>(settingDtos.Count);
        var hasCreditLimitPolicySetting = false;
        foreach (var s in settingDtos)
        {
            if (string.Equals(s.Key.Trim(), CreditLimitPolicySupport.SettingKey, StringComparison.OrdinalIgnoreCase))
            {
                if (s.BranchId.HasValue)
                {
                    return new ImportResultDto(false, new(),
                        "invalid_credit_limit_policy: Credit limit policy is tenant-wide and cannot be scoped to a branch.");
                }

                if (hasCreditLimitPolicySetting)
                {
                    return new ImportResultDto(false, new(),
                        "invalid_credit_limit_policy: Backup contains duplicate credit limit policy settings.");
                }

                hasCreditLimitPolicySetting = true;
                try
                {
                    var normalizedMode = CreditLimitPolicySupport.ParseAndValidateJson(s.ValueJson, isStored: false);
                    settingEntitiesToRestore.Add(Setting.Create(
                        s.TenantId,
                        branchId: null,
                        CreditLimitPolicySupport.SettingKey,
                        CreditLimitPolicySupport.Serialize(normalizedMode)));
                }
                catch (DomainValidationException ex)
                {
                    return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
                }
            }
            else
            {
                settingEntitiesToRestore.Add(Setting.Create(s.TenantId, s.BranchId, s.Key, s.ValueJson));
            }
        }

        // 2. Lift RLS branch restriction for this transaction while keeping tenant_id strictly pinned
        await _db.ExecuteRawSqlAsync("SET LOCAL app.all_branches = 'true'", Array.Empty<object>(), ct);

        var liveEncryptionKeyStates = await _db.Set<TenantEncryptionKey>().IgnoreQueryFilters()
            .AsNoTracking()
            .Where(k => k.TenantId == tenantId)
            .Select(k => new { k.KeyVersion, k.Status })
            .ToListAsync(ct);

        if (encryptionKeyEntities.Count == 0 && liveEncryptionKeyStates.Count > 0)
        {
            return new ImportResultDto(
                false,
                new(),
                "encryption_keys_missing_from_backup: Backup cannot clear existing tenant encryption keys without replacement key records.");
        }

        var liveRevokedVersions = liveEncryptionKeyStates
            .Where(k => k.Status == EncryptionKeyStatus.Revoked)
            .Select(k => k.KeyVersion)
            .ToHashSet();

        var snapshotKeyByVersion = encryptionKeyEntities.ToDictionary(k => k.KeyVersion);
        if (orderedDocumentAttachments.Any(d =>
                d.IsEncrypted
                && (!d.EncryptionKeyVersion.HasValue || !snapshotKeyByVersion.ContainsKey(d.EncryptionKeyVersion.Value))))
        {
            return new ImportResultDto(
                false,
                new(),
                "encryption_key_not_found: Backup contains encrypted document attachments referencing encryption key versions absent from the backup.");
        }

        if (_objectStorage is not null && orderedDocumentAttachments.Count > 0)
        {
            foreach (var doc in orderedDocumentAttachments)
            {
                var storedObj = await _objectStorage.GetAsync(doc.StorageBucket, doc.StorageKey, ct);
                if (storedObj is null || storedObj.Content.Length == 0)
                {
                    return new ImportResultDto(
                        false,
                        new(),
                        $"attachment_storage_missing: Archived object '{doc.StorageBucket}/{doc.StorageKey}' for attachment '{doc.Id}' is missing from object storage.");
                }

                var actualHash = DocumentFileValidator.ComputeSha256Hex(storedObj.Content);
                if (!string.Equals(actualHash, doc.StorageSha256, StringComparison.OrdinalIgnoreCase))
                {
                    return new ImportResultDto(
                        false,
                        new(),
                        $"attachment_integrity_failed: Archived object '{doc.StorageBucket}/{doc.StorageKey}' for attachment '{doc.Id}' failed SHA-256 checksum verification.");
                }
            }
        }

        if (liveRevokedVersions.Any(v =>
                !snapshotKeyByVersion.TryGetValue(v, out var restoredKey)
                || restoredKey.Status != EncryptionKeyStatus.Revoked))
        {
            return new ImportResultDto(
                false,
                new(),
                "encryption_key_revocation_rollback_not_allowed: Backup snapshot must preserve every encryption key version already revoked on this business.");
        }

        // Capture existing device identifiers before delete_tenant_data_for_restore removes them so
        // in-memory authorization caches for both removed and restored devices invalidate post-commit.
        var existingDeviceIds = await _db.Set<Device>().IgnoreQueryFilters()
            .Where(d => d.TenantId == tenantId)
            .Select(d => d.DeviceId)
            .ToListAsync(ct);

        // Pre-upgrade v2 backups omit IdempotencyKeys (`null`), whereas newer backups can send `[]` explicitly.
        // For omitted collections, preserve only live replay keys whose operations exist in the restored snapshot
        // (excluding recovery.configure receipts whose passphrase may differ from the restored key's wrapping).
        // Even when an explicit collection is supplied, preserve live key-lifecycle receipts (rotate/revoke)
        // whose restored key records remain present so retries never duplicate rotations or revocations.
        var liveKeys = await _db.Set<IdempotencyRecord>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(ik => ik.TenantId == tenantId
                && ik.Endpoint != "tenant.import"
                && ik.ResponseBodyJson != null)
            .ToListAsync(ct);

        if (!hasExplicitIdempotencyKeys)
        {
            idempotencyEntities = liveKeys
                .Where(ik => ik.Endpoint != "security.keys.recovery.configure"
                    && importedUserIds.Contains(ik.UserId)
                    && ReferencesRestoredSnapshot(ik, snapshotIds))
                .DistinctBy(ik => (ik.TenantId, ik.UserId, ik.Endpoint, ik.Key))
                .Select(ik => IdempotencyRecord.Rehydrate(
                    tenantId, ik.UserId, ik.Key, ik.Endpoint, ik.RequestHash,
                    ik.ResponseStatus, ik.ResponseBodyJson!, ik.CreatedAt, ik.OperationId, ik.EffectRef))
                .ToList();
        }
        else if (encryptionKeyEntities.Count > 0)
        {
            var existingTupleSet = idempotencyEntities
                .Select(ik => (ik.TenantId, ik.UserId, ik.Endpoint, ik.Key))
                .ToHashSet();

            var preservedLiveKeyReceipts = liveKeys
                .Where(ik => (ik.Endpoint == "security.keys.rotate" || ik.Endpoint.StartsWith("security.keys.revoke:", StringComparison.Ordinal))
                    && importedUserIds.Contains(ik.UserId)
                    && !existingTupleSet.Contains((tenantId, ik.UserId, ik.Endpoint, ik.Key))
                    && ReferencesRestoredSnapshot(ik, snapshotIds))
                .Select(ik => IdempotencyRecord.Rehydrate(
                    tenantId, ik.UserId, ik.Key, ik.Endpoint, ik.RequestHash,
                    ik.ResponseStatus, ik.ResponseBodyJson!, ik.CreatedAt, ik.OperationId, ik.EffectRef));

            idempotencyEntities.AddRange(preservedLiveKeyReceipts);
        }

        // 3. Reverse dependency deletion via sanctioned SECURITY DEFINER function
        // (preserves append-only table invariant while allowing authorized tenant disaster recovery)
        await _db.ExecuteRawSqlAsync("SELECT public.delete_tenant_data_for_restore({0})", new object[] { tenantId }, ct);

        var counts = new Dictionary<string, int>();

        // 4. Update or restore Tenant
        if (tenantDto != null)
        {
            var existingTenant = await _db.Set<Tenant>().IgnoreQueryFilters().FirstOrDefaultAsync(t => t.Id == tenantId, ct);
            if (existingTenant != null)
            {
                existingTenant.Rename(tenantDto.Name);
                existingTenant.SetSubdomain(tenantDto.Subdomain);
                existingTenant.SetFeatures(tenantDto.FeaturesJson);
                if (tenantDto.IsActive) existingTenant.Activate(); else existingTenant.Deactivate();
            }
            else
            {
                var newTenant = Tenant.Rehydrate(tenantDto.Id, tenantDto.Name, tenantDto.Subdomain, tenantDto.IsActive, tenantDto.Timezone, tenantDto.FeaturesJson, tenantDto.CreatedAt);
                await _db.Set<Tenant>().AddAsync(newTenant, ct);
            }
            await _db.SaveChangesAsync(ct);
            counts["tenants"] = 1;
        }

        // 5. Forward dependency insertion

        // LocationTypes (must precede Branches because branches.location_type_id references location_types.id).
        // Legacy backups omitting LocationTypes initialize built-in definitions so administration & capability updates stay functional.
        var locationTypeIdByCode = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        if (request.Backup.LocationTypes is null)
        {
            var now = _clock?.UtcNow ?? request.Backup.ExportedAt;
            var builtInEntities = LocationTypeCodes.BuiltInDefaults
                .Select(d => LocationTypeDefinition.Create(
                    tenantId, d.Code, d.Name, d.MaintainsCashBalance, d.HoldsInventory, isBuiltIn: true, createdAt: now))
                .ToList();
            await _db.Set<LocationTypeDefinition>().AddRangeAsync(builtInEntities, ct);
            foreach (var def in builtInEntities)
            {
                locationTypeIdByCode[def.Code] = def.Id;
            }
            counts["location_types"] = builtInEntities.Count;
        }
        else
        {
            if (locationTypeDtos.Count > 0)
            {
                var locationTypeEntities = locationTypeDtos.Select(lt => LocationTypeDefinition.Rehydrate(
                    lt.Id, lt.TenantId, lt.Code, lt.Name, lt.MaintainsCashBalance, lt.HoldsInventory, lt.IsBuiltIn, lt.IsActive, lt.CreatedAt
                )).ToList();
                await _db.Set<LocationTypeDefinition>().AddRangeAsync(locationTypeEntities, ct);
                foreach (var def in locationTypeEntities)
                {
                    locationTypeIdByCode[def.Code] = def.Id;
                }
                counts["location_types"] = locationTypeEntities.Count;
            }
        }

        // Branches
        if (branchDtos.Count > 0)
        {
            var branchEntities = branchDtos.Select(b =>
            {
                var locCode = string.IsNullOrWhiteSpace(b.LocationType) ? LocationTypeCodes.Shop : b.LocationType;
                var resolvedLocationTypeId = b.LocationTypeId;
                if (!resolvedLocationTypeId.HasValue && locationTypeIdByCode.TryGetValue(locCode, out var mappedTypeId))
                {
                    resolvedLocationTypeId = mappedTypeId;
                }
                return Branch.Rehydrate(
                    b.Id, b.TenantId, b.Code, b.Name, b.Address, b.Phone, b.Email, b.Gstin, b.IsActive, b.CreatedAt,
                    locCode, b.MaintainsCashBalance, b.HoldsInventory, resolvedLocationTypeId);
            }).ToList();
            await _db.Set<Branch>().AddRangeAsync(branchEntities, ct);
            counts["branches"] = branchEntities.Count;
        }

        // Settings (insert via raw SQL because Setting's logical EF PK treats BranchId as non-nullable while tenant-wide rows store branch_id IS NULL)
        if (settingEntitiesToRestore.Count > 0)
        {
            await _db.SaveChangesAsync(ct);
            foreach (var s in settingEntitiesToRestore)
            {
                if (s.BranchId.HasValue)
                {
                    await _db.ExecuteRawSqlAsync(@"
                        INSERT INTO settings (tenant_id, branch_id, key, value)
                        VALUES ({0}, {1}, {2}, {3}::jsonb)",
                        new object[] { s.TenantId, s.BranchId.Value, s.Key, s.ValueJson },
                        ct);
                }
                else
                {
                    await _db.ExecuteRawSqlAsync(@"
                        INSERT INTO settings (tenant_id, branch_id, key, value)
                        VALUES ({0}, NULL, {1}, {2}::jsonb)",
                        new object[] { s.TenantId, s.Key, s.ValueJson },
                        ct);
                }
            }
            counts["settings"] = settingEntitiesToRestore.Count;
        }

        // RolePermissions & Roles
        var permsByRoleId = rolePermissionDtos
            .GroupBy(rp => rp.RoleId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.PermissionCode).ToHashSet(StringComparer.Ordinal));

        if (roleDtos.Count > 0)
        {
            var roleEntities = roleDtos.Select(r =>
            {
                var inferredLegacyOwner = isLegacySchema
                    && string.Equals(r.Name.Trim(), StandardRoles.Owner, StringComparison.OrdinalIgnoreCase)
                    && permsByRoleId.TryGetValue(r.Id, out var rPerms)
                    && rPerms.Contains(PermissionCatalog.UsersManage)
                    && rPerms.Contains(PermissionCatalog.SettingsManage)
                    && rPerms.Contains(PermissionCatalog.BranchesManage);

                return Role.Rehydrate(r.Id, r.TenantId, r.Name, r.IsOwner || inferredLegacyOwner);
            }).ToList();
            await _db.Set<Role>().AddRangeAsync(roleEntities, ct);
            counts["roles"] = roleEntities.Count;
        }

        if (rolePermissionDtos.Count > 0)
        {
            var rolePermEntities = rolePermissionDtos.Select(rp => RolePermission.Create(
                rp.RoleId, rp.PermissionCode
            )).ToList();
            await _db.Set<RolePermission>().AddRangeAsync(rolePermEntities, ct);
            counts["role_permissions"] = rolePermEntities.Count;
        }

        // Users
        if (userDtos.Count > 0)
        {
            var userEntities = userDtos.Select(u => User.Rehydrate(
                u.Id, u.TenantId, u.Email, u.PasswordHash, u.DisplayName, u.TokenVersion, u.IsActive, u.CreatedAt
            )).ToList();
            await _db.Set<User>().AddRangeAsync(userEntities, ct);
            counts["users"] = userEntities.Count;
        }

        // UserBranches
        if (userBranchDtos.Count > 0)
        {
            var userBranchEntities = userBranchDtos.Select(ub => UserBranch.Create(
                ub.UserId, ub.BranchId, ub.IsDefault
            )).ToList();
            await _db.Set<UserBranch>().AddRangeAsync(userBranchEntities, ct);
            counts["user_branches"] = userBranchEntities.Count;
        }

        // UserRoleAssignments
        if (userRoleDtos.Count > 0)
        {
            // Flush staged Roles, Users, Branches to DB so foreign keys exist for raw SQL inserts
            await _db.SaveChangesAsync(ct);
            var branchSpecific = userRoleDtos.Where(ura => ura.BranchId.HasValue).Select(ura => UserRoleAssignment.Create(
                ura.UserId, ura.RoleId, ura.BranchId
            )).ToList();
            if (branchSpecific.Count > 0)
            {
                await _db.Set<UserRoleAssignment>().AddRangeAsync(branchSpecific, ct);
            }

            foreach (var ura in userRoleDtos.Where(ura => !ura.BranchId.HasValue))
            {
                await _db.ExecuteRawSqlAsync(
                    "INSERT INTO user_role_assignments (user_id, role_id, branch_id) VALUES ({0}, {1}, NULL)",
                    new object[] { ura.UserId, ura.RoleId }, ct);
            }
            counts["user_role_assignments"] = userRoleDtos.Count;
        }

        // ApprovalRequests & ApprovalThresholds (must precede purchases, sales, supplier_transactions,
        // and expenses so intermediate flushes like converted estimates satisfy FK constraints).
        if (approvalEntities.Count > 0)
        {
            await _db.Set<ApprovalRequest>().AddRangeAsync(approvalEntities, ct);
            counts["approval_requests"] = approvalEntities.Count;
        }

        if (approvalThresholdEntities.Count > 0)
        {
            await _db.Set<ApprovalThreshold>().AddRangeAsync(approvalThresholdEntities, ct);
            counts["approval_thresholds"] = approvalThresholdEntities.Count;
        }

        // ProductCategories & CategoryAttributes (must precede Products for CategoryId FK)
        if (productCategoryDtos.Count > 0)
        {
            var categoryEntities = productCategoryDtos.Select(c => ProductCategory.Rehydrate(
                c.Id, c.TenantId, c.Name, c.Description, c.IsActive, c.CreatedAt
            )).ToList();
            await _db.Set<ProductCategory>().AddRangeAsync(categoryEntities, ct);
            counts["product_categories"] = categoryEntities.Count;
        }

        if (categoryAttributeDtos.Count > 0)
        {
            var attributeEntities = categoryAttributeDtos.Select(a => CategoryAttribute.Rehydrate(
                a.Id, a.TenantId, a.CategoryId, a.Key, a.Name, a.DataType, a.IsRequired,
                a.Unit, a.AllowedValues, a.SortOrder, a.CreatedAt
            )).ToList();
            await _db.Set<CategoryAttribute>().AddRangeAsync(attributeEntities, ct);
            counts["category_attributes"] = attributeEntities.Count;
        }

        // Products
        if (productDtos.Count > 0)
        {
            var productEntities = productDtos.Select(p => Product.Rehydrate(
                p.Id, p.TenantId, p.Name, p.Category, p.SellPrice, p.PurchasePrice, p.GstRate,
                p.IsTaxable, p.HsnCode, p.Description, p.IsActive, p.CreatedAt,
                isSerialized: p.IsSerialized, warrantyMonths: p.WarrantyMonths, requiresSerialForWarranty: p.RequiresSerialForWarranty,
                savingsSpecialPrice: p.SavingsSpecialPrice,
                unitOfMeasure: p.UnitOfMeasure,
                allowDecimalQty: p.AllowDecimalQty,
                secondaryUnitOfMeasure: p.SecondaryUnitOfMeasure,
                secondaryToBaseFactor: p.SecondaryToBaseFactor,
                mrp: p.Mrp,
                exchangePrice: p.ExchangePrice,
                categoryId: p.CategoryId
            )).ToList();
            await _db.Set<Product>().AddRangeAsync(productEntities, ct);
            counts["products"] = productEntities.Count;
        }

        // ProductVariants (must precede BranchInventory, StockCountLines, ProductBarcodes, and PendingStockDiscrepancies)
        if (productVariantDtos.Count > 0)
        {
            var variantEntities = productVariantDtos.Select(v => ProductVariant.Rehydrate(
                v.Id, v.TenantId, v.ProductId, v.Sku, v.Name, v.SellPrice, v.PurchasePrice,
                v.AttributeValues, v.IsDefault, v.IsActive, v.CreatedAt,
                v.WholesalePrice, v.MinimumSellingPrice, v.SavingsSpecialPrice,
                unitOfMeasure: v.UnitOfMeasure,
                allowDecimalQty: v.AllowDecimalQty,
                secondaryUnitOfMeasure: v.SecondaryUnitOfMeasure,
                secondaryToBaseFactor: v.SecondaryToBaseFactor,
                mrp: v.Mrp,
                exchangePrice: v.ExchangePrice
            )).ToList();
            await _db.Set<ProductVariant>().AddRangeAsync(variantEntities, ct);
            counts["product_variants"] = variantEntities.Count;
        }

        // ProductBarcodes
        if (productBarcodeDtos.Count > 0)
        {
            var barcodeEntities = productBarcodeDtos.Select(b => ProductBarcode.Rehydrate(
                b.Id, b.TenantId, b.ProductId, b.ProductVariantId, b.Barcode,
                b.BarcodeType, b.Format, b.IsPrimary, b.CreatedByUserId, b.CreatedAt,
                b.NormalizedBarcode
            )).ToList();
            await _db.Set<ProductBarcode>().AddRangeAsync(barcodeEntities, ct);
            counts["product_barcodes"] = barcodeEntities.Count;
        }

        // BranchInventory (reconstruct in-transit stock for legacy backups that predate InTransitQty)
        if (branchInvDtos.Count > 0)
        {
            var isLegacyTransferBackup = request.Backup.InventoryTransferReceipts is null;
            var pendingByBranchProduct = isLegacyTransferBackup
                ? transferDtos
                    .Where(t => (string.Equals(t.Status, TransferStatus.Pending, StringComparison.OrdinalIgnoreCase)
                              || string.Equals(t.Status, TransferStatus.PartiallyReceived, StringComparison.OrdinalIgnoreCase))
                             && t.ProductVariantId is null)
                    .GroupBy(t => (t.FromBranchId, t.ProductId))
                    .ToDictionary(g => g.Key, g => g.Sum(t => Math.Max(0m, t.Qty - t.ReceivedQty - t.DamagedQty - t.ShortQty)))
                : new Dictionary<(Guid FromBranchId, Guid ProductId), decimal>();

            var branchInvEntities = branchInvDtos.Select(bi =>
            {
                var inTransitQty = bi.InTransitQty;
                if (inTransitQty == 0 && pendingByBranchProduct.TryGetValue((bi.BranchId, bi.ProductId), out var legacyInTransit))
                {
                    inTransitQty = legacyInTransit;
                }
                return BranchInventory.Rehydrate(
                    bi.Id, bi.TenantId, bi.BranchId, bi.ProductId, bi.StockQty, bi.CostPrice,
                    bi.SellPriceOverride, bi.LowStockThreshold, bi.ProductVariantId, inTransitQty, bi.DamagedQty);
            }).ToList();
            await _db.Set<BranchInventory>().AddRangeAsync(branchInvEntities, ct);
            counts["branch_inventory"] = branchInvEntities.Count;
        }

        // Suppliers (must precede Purchases due to fk_purchases_supplier)
        if (supplierDtos.Count > 0)
        {
            var supplierEntities = supplierDtos.Select(s => Supplier.Rehydrate(
                s.Id, s.TenantId, s.Name, s.Phone, s.Address, s.BrandOrCategory, s.Notes, s.CreatedAt, s.Gstin
            )).ToList();
            await _db.Set<Supplier>().AddRangeAsync(supplierEntities, ct);
            counts["suppliers"] = supplierEntities.Count;
        }

        // ImportBatches (must precede Purchases if purchases reference ImportBatchId, preserves supplier-invoice SourceRef deduplication)
        if (importBatchDtos.Count > 0)
        {
            var importBatchEntities = importBatchDtos.Select(ib => ImportBatch.Rehydrate(
                ib.Id, ib.TenantId, ib.BranchId, ib.SourceType, ib.SourceRef,
                ib.Status, ib.RecordCounts, ib.CreatedBy, ib.CreatedAt
            )).ToList();
            await _db.Set<ImportBatch>().AddRangeAsync(importBatchEntities, ct);
            counts["import_batches"] = importBatchEntities.Count;
        }

        // DocumentAttachments (must precede PurchaseExtractionDrafts due to source_attachment_id FK)
        if (orderedDocumentAttachments.Count > 0)
        {
            await _db.Set<DocumentAttachment>().AddRangeAsync(orderedDocumentAttachments, ct);
            counts["document_attachments"] = orderedDocumentAttachments.Count;
        }

        // PurchaseExtractionDrafts (must precede PurchaseInvoices due to source_extraction_draft_id FK)
        if (purchaseExtractionDraftDtos.Count > 0)
        {
            var draftEntities = new List<PurchaseExtractionDraft>(purchaseExtractionDraftDtos.Count);
            foreach (var d in purchaseExtractionDraftDtos)
            {
                try
                {
                    draftEntities.Add(PurchaseExtractionDraft.Rehydrate(
                        d.Id, d.TenantId, d.BranchId, d.SourceAttachmentId,
                        d.ExtractionSource, d.ExtractionEngine, d.ExtractionEngineVersion, d.OnDeviceProcessed,
                        d.Status, d.ExtractedPayloadJson, d.ReviewedPayloadJson, d.RawOcrText,
                        d.SupplierInvoiceNo, d.SupplierName, d.PurchaseDate,
                        d.LineCount, d.UncertainLineCount, d.UnmatchedLineCount,
                        d.HasUncertainMatches, d.AllUncertainLinesResolved, d.ComputedTotalAmount,
                        d.CreatedByUserId, d.CreatedByDeviceId, d.OperationId, d.CreatedAt,
                        d.ReviewedByUserId, d.ReviewedByDeviceId, d.ReviewedAt,
                        d.ConfirmedByUserId, d.ConfirmedByDeviceId, d.ConfirmedAt, d.PostedPurchaseInvoiceId,
                        d.RejectedByUserId, d.RejectedByDeviceId, d.RejectedAt, d.RejectionReason));
                }
                catch (DomainValidationException ex)
                {
                    return new ImportResultDto(false, new(), $"{ex.Code}: {ex.Message}");
                }
            }
            await _db.Set<PurchaseExtractionDraft>().AddRangeAsync(draftEntities, ct);
            counts["purchase_extraction_drafts"] = draftEntities.Count;
        }

        // PurchaseInvoices (inserted before Purchases to satisfy purchases.purchase_invoice_id FK; synthesize for legacy backups)
        if (hasExplicitPurchaseInvoices && purchaseInvoiceDtos.Count > 0)
        {
            var invoiceEntities = purchaseInvoiceDtos.Select(pi => PurchaseInvoice.Rehydrate(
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
            )).ToList();
            await _db.Set<PurchaseInvoice>().AddRangeAsync(invoiceEntities, ct);
            counts["purchase_invoices"] = invoiceEntities.Count;
        }
        else if (!hasExplicitPurchaseInvoices && purchaseDtos.Count > 0)
        {
            var legacyInvoiceEntities = purchaseDtos.Select(p =>
            {
                var lineGross = Money.Round2(p.Qty * p.PurchaseRate);
                var landed = p.TotalLandedCost ?? Money.Round2(lineGross + p.Freight - p.PurchaseDiscount + p.NonCreditableTax + p.OtherAdjustments);
                var total = Money.Round2(p.TotalAmount ?? landed);
                var paid = Money.Round2(p.AmountPaid ?? 0m);
                var outstanding = p.OutstandingAmount.HasValue ? Money.Round2(p.OutstandingAmount.Value) : Money.Round2(total - paid);
                return PurchaseInvoice.Rehydrate(
                    p.Id, p.TenantId, p.BranchId, p.SupplierId,
                    p.SupplierName, p.SupplierPhone, p.SupplierAddress, supplierGstin: null,
                    p.SellerName, p.SellerPhone, p.SellerAddress,
                    p.SupplierInvoiceNo, normalizedSupplierInvoiceNo: null, financialYear: null,
                    p.PurchaseDate, p.DocumentClassification, placeOfSupplyStateCode: null, isInterState: false, p.ImportBatchId,
                    subtotal: lineGross, lineDiscountTotal: 0m,
                    freight: p.Freight, purchaseDiscount: p.PurchaseDiscount,
                    nonCreditableTax: p.NonCreditableTax, otherAdjustments: p.OtherAdjustments,
                    creditableTaxTotal: 0m, lineNonCreditableTaxTotal: 0m, nonCreditableTaxTotal: p.NonCreditableTax,
                    totalTax: p.NonCreditableTax, totalCgst: 0m, totalSgst: 0m, totalIgst: 0m,
                    totalLandedCost: landed, totalAmount: total,
                    printedBillTotal: null, roundOffVariance: null,
                    amountPaid: paid, outstandingAmount: outstanding,
                    paymentMode: p.PaymentMode, paymentAccountId: p.PaymentAccountId,
                    supplierPaymentApprovalRequestId: p.SupplierPaymentApprovalRequestId,
                    reclassifiedByUserId: p.ReclassifiedByUserId,
                    reclassifiedAt: p.ReclassifiedAt,
                    reclassificationReason: p.ReclassificationReason,
                    duplicateOverrideByUserId: null, duplicateOverrideAt: null, duplicateOverrideReason: null,
                    createdBy: p.CreatedBy, createdAt: p.CreatedAt,
                    deviceId: p.DeviceId, operationId: p.OperationId);
            }).ToList();
            await _db.Set<PurchaseInvoice>().AddRangeAsync(legacyInvoiceEntities, ct);
            counts["purchase_invoices"] = legacyInvoiceEntities.Count;
        }

        // Purchases
        if (purchaseDtos.Count > 0)
        {
            var purchaseEntities = purchaseDtos.Select(p => Purchase.Rehydrate(
                p.Id, p.TenantId, p.BranchId, p.ProductId, p.Qty, p.PurchaseRate, p.SupplierId,
                p.SupplierName, p.SupplierPhone, p.SupplierAddress, p.SellerName, p.SellerPhone,
                p.SellerAddress, p.SupplierInvoiceNo, p.ImportBatchId, p.PurchaseDate, p.CreatedBy, p.CreatedAt,
                p.DeviceId, p.OperationId,
                productVariantId: p.ProductVariantId,
                freight: p.Freight, purchaseDiscount: p.PurchaseDiscount,
                nonCreditableTax: p.NonCreditableTax, otherAdjustments: p.OtherAdjustments,
                totalLandedCost: p.TotalLandedCost, recognizedUnitCost: p.RecognizedUnitCost,
                totalAmount: p.TotalAmount, amountPaid: p.AmountPaid, outstandingAmount: p.OutstandingAmount,
                paymentMode: p.PaymentMode, paymentAccountId: p.PaymentAccountId,
                documentClassification: p.DocumentClassification,
                reclassifiedByUserId: p.ReclassifiedByUserId,
                reclassifiedAt: p.ReclassifiedAt,
                reclassificationReason: p.ReclassificationReason,
                supplierPaymentApprovalRequestId: p.SupplierPaymentApprovalRequestId,
                purchaseInvoiceId: p.PurchaseInvoiceId ?? p.Id,
                lineNumber: p.LineNumber,
                lineDiscount: p.LineDiscount,
                lineSubtotal: p.LineSubtotal,
                hsnCode: p.HsnCode,
                gstRate: p.GstRate,
                isTaxCreditable: p.IsTaxCreditable,
                cgst: p.Cgst, sgst: p.Sgst, igst: p.Igst,
                creditableTax: p.CreditableTax,
                lineNonCreditableTax: p.LineNonCreditableTax,
                allocatedNonCreditableTax: p.AllocatedNonCreditableTax
            )).ToList();
            await _db.Set<Purchase>().AddRangeAsync(purchaseEntities, ct);
            counts["purchases"] = purchaseEntities.Count;
        }

        // InventoryImeis
        if (imeiDtos.Count > 0)
        {
            var imeiEntities = imeiDtos.Select(i => InventoryImei.Rehydrate(
                i.Id, i.TenantId, i.BranchId, i.ProductId, i.PurchaseId, i.Imei, i.Status,
                i.SaleId, i.SaleItemId, i.ReturnId, i.PurchaseDate, i.PurchasePrice, i.CreatedAt
            )).ToList();
            await _db.Set<InventoryImei>().AddRangeAsync(imeiEntities, ct);
            counts["inventory_imeis"] = imeiEntities.Count;
        }

        // InventoryTransfers (preserves pending in-transit transfers & received history across restore)
        if (transferDtos.Count > 0)
        {
            var isLegacyTransferBackup = request.Backup.InventoryTransferReceipts is null;
            var legacyTransferCosts = isLegacyTransferBackup
                ? movementDtos
                    .Where(m => string.Equals(m.MovementType, MovementType.TransferOut, StringComparison.OrdinalIgnoreCase)
                             && string.Equals(m.RefType, "Transfer", StringComparison.OrdinalIgnoreCase)
                             && m.UnitCost > 0m)
                    .GroupBy(m => m.RefId, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First().UnitCost, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);

            var transferEntities = transferDtos.Select(t =>
            {
                var receivedQty = t.ReceivedQty;
                if (string.Equals(t.Status, TransferStatus.Received, StringComparison.OrdinalIgnoreCase)
                    && receivedQty == 0 && t.DamagedQty == 0 && t.ShortQty == 0)
                {
                    receivedQty = t.Qty;
                }
                var unitCost = t.UnitCost;
                if (unitCost == 0m && legacyTransferCosts.TryGetValue(t.Id.ToString(), out var recoveredCost))
                {
                    unitCost = recoveredCost;
                }
                return InventoryTransfer.Rehydrate(
                    t.Id, t.TenantId, t.FromBranchId, t.ToBranchId, t.ProductId,
                    t.Qty, t.Status, t.ImeiIds, t.CreatedBy, t.CreatedAt, t.ReceivedBy, t.ReceivedAt,
                    t.DeviceId, t.OperationId, t.ReceivedDeviceId, t.ReceivedOperationId,
                    t.ProductVariantId, unitCost, receivedQty, t.DamagedQty, t.ShortQty,
                    t.DispatchedBy, t.DispatchedAt, t.ClosedBy, t.ClosedAt, t.CloseReason);
            }).ToList();
            await _db.Set<InventoryTransfer>().AddRangeAsync(transferEntities, ct);
            counts["inventory_transfers"] = transferEntities.Count;
        }

        if (transferReceiptDtos.Count > 0)
        {
            var receiptEntities = transferReceiptDtos.Select(r => InventoryTransferReceipt.Rehydrate(
                r.Id, r.TenantId, r.TransferId, r.BranchId, r.ReceivedQty, r.DamagedQty, r.ShortQty,
                r.Notes, r.ReceivedBy, r.ReceivedAt, r.DeviceId, r.OperationId
            )).ToList();
            await _db.Set<InventoryTransferReceipt>().AddRangeAsync(receiptEntities, ct);
            counts["inventory_transfer_receipts"] = receiptEntities.Count;
        }

        if (transferDiscrepancyDtos.Count > 0)
        {
            var discrepancyEntities = transferDiscrepancyDtos.Select(d => InventoryTransferDiscrepancy.Rehydrate(
                d.Id, d.TenantId, d.TransferId, d.TransferReceiptId, d.FromBranchId, d.ToBranchId,
                d.ProductId, d.ProductVariantId, d.DiscrepancyType, d.Qty, d.UnitCost, d.Reason,
                d.RecordedBy, d.RecordedAt, d.DeviceId, d.OperationId
            )).ToList();
            await _db.Set<InventoryTransferDiscrepancy>().AddRangeAsync(discrepancyEntities, ct);
            counts["inventory_transfer_discrepancies"] = discrepancyEntities.Count;
        }

        // StockCountSessions
        if (stockCountSessionDtos.Count > 0)
        {
            var sessionEntities = stockCountSessionDtos.Select(s => StockCountSession.Rehydrate(
                s.Id, s.TenantId, s.BranchId, s.CountNumber, s.Status, s.Notes,
                s.CreatedAt, s.CreatedBy, s.ReconciledAt, s.ReconciledBy,
                s.CancelledAt, s.CancelledBy, s.CancelReason, s.DeviceId, s.OperationId
            )).ToList();
            await _db.Set<StockCountSession>().AddRangeAsync(sessionEntities, ct);
            counts["stock_count_sessions"] = sessionEntities.Count;
        }

        // StockCountLines
        if (stockCountLineDtos.Count > 0)
        {
            var lineEntities = stockCountLineDtos.Select(l => StockCountLine.Rehydrate(
                l.Id, l.TenantId, l.SessionId, l.ProductId, l.ProductVariantId,
                l.SystemQty, l.CountedQty, l.UnitCost, l.Notes
            )).ToList();
            await _db.Set<StockCountLine>().AddRangeAsync(lineEntities, ct);
            counts["stock_count_lines"] = lineEntities.Count;
        }

        // InventoryMovements
        if (movementDtos.Count > 0)
        {
            var movementEntities = movementDtos.Select(m => InventoryMovement.Rehydrate(
                m.Id, m.TenantId, m.BranchId, m.ProductId, m.ImeiId, m.MovementType, m.QtyDelta,
                m.UnitCost, m.RefType, m.RefId, m.CreatedAt, m.CreatedBy, m.DeviceId, m.OperationId
            )).ToList();
            await _db.Set<InventoryMovement>().AddRangeAsync(movementEntities, ct);
            counts["inventory_movements"] = movementEntities.Count;
        }

        // Customers
        if (customerEntities.Count > 0)
        {
            await _db.Set<Customer>().AddRangeAsync(customerEntities, ct);
            counts["customers"] = customerEntities.Count;
        }

        // Sales
        if (saleDtos.Count > 0)
        {
            var deferredLinks = new List<(Sale Entity, Guid LinkedTaxInvoiceId)>();
            var saleEntities = new List<Sale>(saleDtos.Count);
            foreach (var s in saleDtos)
            {
                var entity = Sale.Rehydrate(
                    s.Id, s.TenantId, s.BranchId, s.InvoiceNumber, s.InvoiceType, s.SaleDate,
                    s.CustomerId, s.CustomerName, s.CustomerGstin, s.TotalTaxable, s.TotalCgst,
                    s.TotalSgst, s.GrandTotal, s.Discount, s.AmountPaid, s.Status, s.PaymentMode,
                    s.GiftDetailsJson, s.Description, s.Irn, s.IrnAckNo, s.IrnQrData, s.CreatedBy,
                    s.CreatedAt, s.ConvertedFromEstimateId, linkedTaxInvoiceId: null,
                    deviceId: s.DeviceId, operationId: s.OperationId,
                    dueDate: s.DueDate,
                    savingsBenefitDiscountAmount: s.SavingsBenefitDiscountAmount,
                    savingsBenefitPercent: s.SavingsBenefitPercent,
                    savingsStackOverrideApprovalRequestId: s.SavingsStackOverrideApprovalRequestId,
                    totalIgst: s.TotalIgst,
                    placeOfSupplyStateCode: s.PlaceOfSupplyStateCode);
                if (s.CreditLimitApprovalRequestId.HasValue)
                {
                    entity.AttachCreditLimitApproval(s.CreditLimitApprovalRequestId.Value);
                }
                saleEntities.Add(entity);
                if (s.LinkedTaxInvoiceId.HasValue)
                {
                    deferredLinks.Add((entity, s.LinkedTaxInvoiceId.Value));
                }
            }
            await _db.Set<Sale>().AddRangeAsync(saleEntities, ct);
            if (deferredLinks.Count > 0)
            {
                // Flush before linking estimates -> converted invoices to break mutual self-FK cycles.
                await _db.SaveChangesAsync(ct);
                foreach (var (estimate, linkedId) in deferredLinks)
                {
                    estimate.MarkConvertedToTaxInvoice(linkedId);
                }
            }
            counts["sales"] = saleEntities.Count;
        }

        // SaleItems
        if (saleItemDtos.Count > 0)
        {
            var saleItemEntities = saleItemDtos.Select(si => SaleItem.Rehydrate(
                si.Id, si.TenantId, si.SaleId, si.ProductId, si.ItemName, si.Category,
                si.Qty, si.PricePerUnit, si.PurchasePriceSnapshot, si.HsnSnapshot,
                si.IsGift, si.Taxable, si.Cgst, si.Sgst, si.Imei, serialStatus: si.SerialStatus,
                listPricePerUnit: si.ListPricePerUnit, discountAmount: si.DiscountAmount, discountPercent: si.DiscountPercent,
                isSavingsSpecialPriceApplied: si.IsSavingsSpecialPriceApplied, savingsSpecialPriceSnapshot: si.SavingsSpecialPriceSnapshot,
                unitOfMeasureSnapshot: si.UnitOfMeasureSnapshot,
                enteredQty: si.EnteredQty,
                enteredUnit: si.EnteredUnit,
                igst: si.Igst, gstRateSnapshot: si.GstRateSnapshot
            )).ToList();
            await _db.Set<SaleItem>().AddRangeAsync(saleItemEntities, ct);
            counts["sale_items"] = saleItemEntities.Count;
        }

        // SaleExchanges & SaleExchangeItems
        if (saleExchangeDtos.Count > 0)
        {
            var saleExchangeEntities = saleExchangeDtos.Select(ex => SaleExchange.Rehydrate(
                ex.Id, ex.TenantId, ex.BranchId, ex.OriginalSaleId, ex.ReplacementSaleId, ex.ReturnBranchId,
                ex.ReturnAmount, ex.ReplacementAmount, ex.NetDifference, ex.Direction,
                ex.SettlementAmount, ex.SettlementPaymentMode, ex.Reason, ex.CreatedBy, ex.CreatedAt,
                ex.DeviceId, ex.OperationId
            )).ToList();
            await _db.Set<SaleExchange>().AddRangeAsync(saleExchangeEntities, ct);
            counts["sale_exchanges"] = saleExchangeEntities.Count;
        }

        if (saleExchangeItemDtos.Count > 0)
        {
            var saleExchangeItemEntities = saleExchangeItemDtos.Select(i => SaleExchangeItem.Rehydrate(
                i.Id, i.TenantId, i.SaleExchangeId, i.OriginalSaleItemId, i.ProductId,
                i.Qty, i.ReturnAmount, i.IsDamaged
            )).ToList();
            await _db.Set<SaleExchangeItem>().AddRangeAsync(saleExchangeItemEntities, ct);
            counts["sale_exchange_items"] = saleExchangeItemEntities.Count;
        }

        // WarrantyRegistrations
        if (warrantyRegDtos.Count > 0)
        {
            var warrantyEntities = warrantyRegDtos.Select(w => WarrantyRegistration.Rehydrate(
                w.Id, w.TenantId, w.BranchId, w.SaleId, w.SaleItemId, w.UnitIndex,
                w.ProductId, w.ProductVariantId, w.CustomerId, w.CustomerNameSnapshot,
                w.InventoryImeiId, w.SerialNumber, w.SerialStatus, w.WarrantyStatus,
                w.WarrantyMonths, w.RequiresSerialForWarranty, w.WarrantyStartDate, w.WarrantyEndDate,
                w.SerialRegisteredByUserId, w.SerialRegisteredAt, w.WarrantyActivatedByUserId, w.WarrantyActivatedAt,
                w.LastUpdatedByUserId, w.LastUpdatedAt, w.CreatedAt
            )).ToList();
            await _db.Set<WarrantyRegistration>().AddRangeAsync(warrantyEntities, ct);
            counts["warranty_registrations"] = warrantyEntities.Count;
        }

        // PendingStockDiscrepancies
        if (pendingDiscrepancyDtos.Count > 0)
        {
            var discrepancyEntities = pendingDiscrepancyDtos.Select(d => PendingStockDiscrepancy.Rehydrate(
                d.Id, d.TenantId, d.BranchId, d.SaleId, d.SaleItemId, d.InvoiceNumber,
                d.ProductId, d.ProductVariantId, d.RequestedQty, d.AvailableQtyBeforeSale,
                d.ShortageQty, d.UnitCost, d.Status, d.IsOfflineSync, d.CreatedBy, d.CreatedAt,
                d.DeviceId, d.OperationId, d.ResolvedBy, d.ResolvedAt, d.ResolutionType,
                d.ResolutionNotes, d.AdjustmentQty, d.AdjustmentReferenceId
            )).ToList();
            await _db.Set<PendingStockDiscrepancy>().AddRangeAsync(discrepancyEntities, ct);
            counts["pending_stock_discrepancies"] = discrepancyEntities.Count;
        }

        // CustomerPayments
        if (custPaymentDtos.Count > 0)
        {
            var custPaymentEntities = custPaymentDtos.Select(cp => CustomerPayment.Rehydrate(
                cp.Id, cp.TenantId, cp.SaleId, cp.Amount, cp.PaymentMode, cp.PaymentDate, cp.ReceivedBy, cp.CreatedAt,
                cp.DeviceId, cp.OperationId, cp.IdempotencyKey, cp.PaymentAccountId
            )).ToList();
            await _db.Set<CustomerPayment>().AddRangeAsync(custPaymentEntities, ct);
            counts["customer_payments"] = custPaymentEntities.Count;
        }

        // CustomerAccountPayments
        if (custAccountPaymentEntities.Count > 0)
        {
            await _db.Set<CustomerAccountPayment>().AddRangeAsync(custAccountPaymentEntities, ct);
            counts["customer_account_payments"] = custAccountPaymentEntities.Count;
        }

        // CreditNotes & CreditNoteItems (sale_exchanges is not yet part of TenantBackupDto, so clear SaleExchangeId on restore to preserve FK integrity and refund cap safety)
        if (creditNoteDtos.Count > 0)
        {
            var creditNoteEntities = creditNoteDtos.Select(cn => CreditNote.Rehydrate(
                cn.Id, cn.TenantId, cn.BranchId, cn.CreditNoteNumber, cn.CreditNoteDate,
                cn.OriginalSaleId, cn.OriginalInvoiceNumber, saleExchangeId: null, cn.CustomerId,
                cn.CustomerName, cn.CustomerGstin, cn.PlaceOfSupplyStateCode, cn.IsInterState,
                cn.IsNoBillReturn, cn.NoBillApprovalRequestId, cn.EvidenceNotes, cn.Reason,
                cn.TotalTaxable, cn.TotalCgst, cn.TotalSgst, cn.TotalIgst, cn.GrandTotal,
                cn.CreatedBy, cn.CreatedAt, cn.DeviceId, cn.OperationId)).ToList();
            await _db.Set<CreditNote>().AddRangeAsync(creditNoteEntities, ct);
            counts["credit_notes"] = creditNoteEntities.Count;
        }
        if (creditNoteItemDtos.Count > 0)
        {
            var creditNoteItemEntities = creditNoteItemDtos.Select(i => CreditNoteItem.Rehydrate(
                i.Id, i.TenantId, i.CreditNoteId, i.OriginalSaleItemId, i.ProductId,
                i.ProductVariantId, i.ItemName, i.Category, i.HsnSnapshot, i.GstRate,
                i.Qty, i.UnitPrice, i.Taxable, i.Cgst, i.Sgst, i.Igst, i.LineTotal,
                i.IsDamaged, i.Imei)).ToList();
            await _db.Set<CreditNoteItem>().AddRangeAsync(creditNoteItemEntities, ct);
            counts["credit_note_items"] = creditNoteItemEntities.Count;
        }

        // DeliveryChallans & DeliveryChallanItems
        if (deliveryChallanDtos.Count > 0)
        {
            var challanEntities = deliveryChallanDtos.Select(dc => DeliveryChallan.Rehydrate(
                dc.Id, dc.TenantId, dc.BranchId, dc.ChallanNumber, dc.ChallanDate,
                dc.ChallanType, dc.CustomerId, dc.RecipientName, dc.RecipientGstin,
                dc.RecipientAddress, dc.PlaceOfSupplyStateCode, dc.VehicleNumber,
                dc.TransporterName, dc.Notes, dc.TotalQty, dc.DeclaredValue, dc.Status,
                dc.ConvertedSaleId, dc.CreatedBy, dc.CreatedAt, dc.DeviceId, dc.OperationId)).ToList();
            await _db.Set<DeliveryChallan>().AddRangeAsync(challanEntities, ct);
            counts["delivery_challans"] = challanEntities.Count;
        }
        if (deliveryChallanItemDtos.Count > 0)
        {
            var challanItemEntities = deliveryChallanItemDtos.Select(i => DeliveryChallanItem.Rehydrate(
                i.Id, i.TenantId, i.DeliveryChallanId, i.ProductId, i.ProductVariantId,
                i.ItemName, i.HsnSnapshot, i.Qty, i.UnitValue, i.LineTotal, i.Imei)).ToList();
            await _db.Set<DeliveryChallanItem>().AddRangeAsync(challanItemEntities, ct);
            counts["delivery_challan_items"] = challanItemEntities.Count;
        }

        // PaymentReceipts (depends on CustomerPayments and CustomerAccountPayments)
        if (paymentReceiptDtos.Count > 0)
        {
            var receiptEntities = paymentReceiptDtos.Select(pr => PaymentReceipt.Rehydrate(
                pr.Id, pr.TenantId, pr.BranchId, pr.ReceiptNumber, pr.ReceiptDate,
                pr.CustomerPaymentId, pr.CustomerAccountPaymentId, pr.SaleId, pr.InvoiceNumber,
                pr.CustomerId, pr.CustomerName, pr.PaymentMode, pr.Amount, pr.Notes,
                pr.CreatedBy, pr.CreatedAt, pr.DeviceId, pr.OperationId)).ToList();
            await _db.Set<PaymentReceipt>().AddRangeAsync(receiptEntities, ct);
            counts["payment_receipts"] = receiptEntities.Count;
        }

        // Financial accounts must be staged before CustomerUdhaari/Reversals (intermediate SaveChangesAsync
        // in employee-advance/savings reversal loops flushes tracked entities early).
        if (financialAccountEntities.Count > 0)
        {
            await _db.Set<FinancialAccount>().AddRangeAsync(financialAccountEntities, ct);
            counts["financial_accounts"] = financialAccountEntities.Count;
        }

        // CustomerUdhaari & CustomerUdhaariReversals (must precede allocations, reminders, and ledger entries)
        if (customerUdhaariEntities.Count > 0)
        {
            await _db.Set<CustomerUdhaari>().AddRangeAsync(customerUdhaariEntities, ct);
            counts["customer_udhaari"] = customerUdhaariEntities.Count;
        }
        if (customerUdhaariReversalEntities.Count > 0)
        {
            await _db.Set<CustomerUdhaariReversal>().AddRangeAsync(customerUdhaariReversalEntities, ct);
            counts["customer_udhaari_reversals"] = customerUdhaariReversalEntities.Count;
        }

        // CustomerPaymentAllocations
        if (custPaymentAllocationEntities.Count > 0)
        {
            await _db.Set<CustomerPaymentAllocation>().AddRangeAsync(custPaymentAllocationEntities, ct);
            counts["customer_payment_allocations"] = custPaymentAllocationEntities.Count;
        }

        // CustomerPaymentAllocationReversals
        if (custPaymentAllocationReversalEntities.Count > 0)
        {
            await _db.Set<CustomerPaymentAllocationReversal>().AddRangeAsync(custPaymentAllocationReversalEntities, ct);
            counts["customer_payment_allocation_reversals"] = custPaymentAllocationReversalEntities.Count;
        }

        // PaymentReminders
        if (paymentReminderEntities.Count > 0)
        {
            await _db.Set<PaymentReminder>().AddRangeAsync(paymentReminderEntities, ct);
            counts["payment_reminders"] = paymentReminderEntities.Count;
        }

        // Wasooli (assignments -> collections -> deposits -> worker cash ledger)
        if (wasooliAssignmentEntities.Count > 0)
        {
            await _db.Set<WasooliAssignment>().AddRangeAsync(wasooliAssignmentEntities, ct);
            counts["wasooli_assignments"] = wasooliAssignmentEntities.Count;
        }
        if (wasooliCollectionEntities.Count > 0)
        {
            await _db.Set<WasooliCollection>().AddRangeAsync(wasooliCollectionEntities, ct);
            counts["wasooli_collections"] = wasooliCollectionEntities.Count;
        }
        if (wasooliDepositEntities.Count > 0)
        {
            await _db.Set<WasooliDeposit>().AddRangeAsync(wasooliDepositEntities, ct);
            counts["wasooli_deposits"] = wasooliDepositEntities.Count;
        }
        if (workerCashLedgerEntities.Count > 0)
        {
            await _db.Set<WorkerCashLedgerEntry>().AddRangeAsync(workerCashLedgerEntities, ct);
            counts["wasooli_worker_cash_ledger_entries"] = workerCashLedgerEntities.Count;
        }

        // CustomerLedgerEntries
        if (custLedgerDtos.Count > 0)
        {
            var custLedgerEntities = custLedgerDtos.Select(cle => CustomerLedgerEntry.Rehydrate(
                0, cle.TenantId, cle.CustomerId, cle.SaleId, cle.EntryType,
                cle.Debit, cle.Credit, cle.BranchId, cle.EntryDate, cle.RefId, cle.CreatedAt,
                cle.CustomerUdhaariId
            )).ToList();
            await _db.Set<CustomerLedgerEntry>().AddRangeAsync(custLedgerEntities, ct);
            counts["customer_ledger_entries"] = custLedgerEntities.Count;
        }

        // SupplierTransactions
        if (supplierTxnDtos.Count > 0)
        {
            var supplierTxnEntities = supplierTxnDtos.Select(st => SupplierTransaction.Rehydrate(
                st.Id, st.TenantId, st.SupplierId, st.BranchId, st.Type, st.Amount,
                st.PaymentMode, st.ReferenceNo, st.TxnDate, st.Notes, st.CreatedBy, st.CreatedAt,
                st.DeviceId, st.OperationId, st.PaymentAccountId, st.ApprovalRequestId
            )).ToList();
            await _db.Set<SupplierTransaction>().AddRangeAsync(supplierTxnEntities, ct);
            counts["supplier_transactions"] = supplierTxnEntities.Count;
        }

        // SupplierLedgerEntries
        if (supplierLedgerDtos.Count > 0)
        {
            var supplierLedgerEntities = supplierLedgerDtos.Select(sle => SupplierLedgerEntry.Rehydrate(
                0, sle.TenantId, sle.SupplierId, sle.BranchId, sle.EntryType,
                sle.Debit, sle.Credit, sle.EntryDate, sle.RefId, sle.CreatedAt
            )).ToList();
            await _db.Set<SupplierLedgerEntry>().AddRangeAsync(supplierLedgerEntities, ct);
            counts["supplier_ledger_entries"] = supplierLedgerEntities.Count;
        }

        // SupplierReturns
        if (supplierReturnDtos.Count > 0)
        {
            var supplierReturnEntities = supplierReturnDtos.Select(sr => SupplierReturn.Rehydrate(
                sr.Id, sr.TenantId, sr.BranchId, sr.ReturnNumber, sr.ReturnDate,
                sr.SupplierId, sr.SupplierPhone, sr.SupplierAddress, sr.TotalQty,
                sr.TotalAmount, sr.SettlementType, sr.Reason, sr.Notes, sr.CreatedBy, sr.CreatedAt,
                sr.DeviceId, sr.OperationId
            )).ToList();
            await _db.Set<SupplierReturn>().AddRangeAsync(supplierReturnEntities, ct);
            counts["supplier_returns"] = supplierReturnEntities.Count;
        }

        // SupplierReturnItems
        if (supplierReturnItemDtos.Count > 0)
        {
            var supplierReturnItemEntities = supplierReturnItemDtos.Select(sri => SupplierReturnItem.Rehydrate(
                sri.Id, sri.TenantId, sri.ReturnId, sri.ProductId, sri.ItemName,
                sri.Qty, sri.PurchasePrice, sri.ReturnRate, sri.LineTotal, sri.ImeiNumbers
            )).ToList();
            await _db.Set<SupplierReturnItem>().AddRangeAsync(supplierReturnItemEntities, ct);
            counts["supplier_return_items"] = supplierReturnItemEntities.Count;
        }

        // DebitNotes & DebitNoteItems (depends on SupplierReturns, Purchases, Suppliers)
        if (debitNoteDtos.Count > 0)
        {
            var debitNoteEntities = debitNoteDtos.Select(dn => DebitNote.Rehydrate(
                dn.Id, dn.TenantId, dn.BranchId, dn.DebitNoteNumber, dn.DebitNoteDate,
                dn.SupplierReturnId, dn.PurchaseId, dn.SupplierInvoiceNumber, dn.SupplierId,
                dn.SupplierName, dn.SupplierGstin, dn.SupplierPhone, dn.SupplierAddress,
                dn.PlaceOfSupplyStateCode, dn.IsInterState, dn.SettlementType, dn.Reason,
                dn.Notes, dn.TotalQty, dn.TotalTaxable, dn.TotalCgst, dn.TotalSgst,
                dn.TotalIgst, dn.GrandTotal, dn.CreatedBy, dn.CreatedAt, dn.DeviceId, dn.OperationId)).ToList();
            await _db.Set<DebitNote>().AddRangeAsync(debitNoteEntities, ct);
            counts["debit_notes"] = debitNoteEntities.Count;
        }
        if (debitNoteItemDtos.Count > 0)
        {
            var debitNoteItemEntities = debitNoteItemDtos.Select(i => DebitNoteItem.Rehydrate(
                i.Id, i.TenantId, i.DebitNoteId, i.SupplierReturnItemId, i.ProductId,
                i.ItemName, i.HsnSnapshot, i.GstRate, i.Qty, i.ReturnRate, i.Taxable,
                i.Cgst, i.Sgst, i.Igst, i.LineTotal, i.ImeiNumbers)).ToList();
            await _db.Set<DebitNoteItem>().AddRangeAsync(debitNoteItemEntities, ct);
            counts["debit_note_items"] = debitNoteItemEntities.Count;
        }

        // ExpenseCategories (must precede Expenses because expenses.category_id references expense_categories.id).
        // Legacy backups omitting ExpenseCategories seed defaults and backfill any distinct expense category names.
        var expenseCategoryIdByName = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        var restoredExpenseCategoryIds = new HashSet<Guid>();
        if (request.Backup.ExpenseCategories is null)
        {
            var now = _clock?.UtcNow ?? request.Backup.ExportedAt;
            var toSeed = new List<ExpenseCategory>();
            var namesSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var defName in ExpenseCategory.Suggested)
            {
                if (namesSeen.Add(defName))
                {
                    var cat = ExpenseCategory.Create(tenantId, defName, now);
                    toSeed.Add(cat);
                    expenseCategoryIdByName[cat.Name] = cat.Id;
                    restoredExpenseCategoryIds.Add(cat.Id);
                }
            }

            foreach (var exp in expenseDtos)
            {
                var safeName = NormalizeLegacyExpenseCategoryName(exp.Category);
                if (safeName is null || !namesSeen.Add(safeName))
                    continue;

                var cat = ExpenseCategory.Create(tenantId, safeName, now);
                toSeed.Add(cat);
                expenseCategoryIdByName[cat.Name] = cat.Id;
                restoredExpenseCategoryIds.Add(cat.Id);
            }

            if (toSeed.Count > 0)
            {
                await _db.Set<ExpenseCategory>().AddRangeAsync(toSeed, ct);
                counts["expense_categories"] = toSeed.Count;
            }
        }
        else if (expenseCategoryDtos.Count > 0)
        {
            var expenseCategoryEntities = expenseCategoryDtos.Select(ec => ExpenseCategory.Rehydrate(
                ec.Id, ec.TenantId, ec.Name, ec.IsActive, ec.CreatedAt, ec.UpdatedAt
            )).ToList();
            await _db.Set<ExpenseCategory>().AddRangeAsync(expenseCategoryEntities, ct);
            foreach (var cat in expenseCategoryEntities)
            {
                expenseCategoryIdByName[cat.Name] = cat.Id;
                restoredExpenseCategoryIds.Add(cat.Id);
            }
            counts["expense_categories"] = expenseCategoryEntities.Count;
        }

        // Expenses
        if (expenseDtos.Count > 0)
        {
            var expenseEntities = expenseDtos.Select(e =>
            {
                Guid? resolvedCategoryId = e.CategoryId.HasValue && restoredExpenseCategoryIds.Contains(e.CategoryId.Value)
                    ? e.CategoryId.Value
                    : null;
                if (resolvedCategoryId is null)
                {
                    var normalizedKey = NormalizeLegacyExpenseCategoryName(e.Category);
                    if (normalizedKey is not null && expenseCategoryIdByName.TryGetValue(normalizedKey, out var mappedId))
                    {
                        resolvedCategoryId = mappedId;
                    }
                }

                var categoryName = e.Category ?? string.Empty;
                return Expense.Rehydrate(
                    e.Id, e.TenantId, e.BranchId, e.Description, e.Amount, categoryName,
                    e.ExpenseDate, e.Notes, e.CreatedBy, e.CreatedAt, e.DeviceId, e.OperationId,
                    resolvedCategoryId, e.PaymentMode, e.PaymentAccountId, e.ApprovalRequestId);
            }).ToList();
            await _db.Set<Expense>().AddRangeAsync(expenseEntities, ct);
            counts["expenses"] = expenseEntities.Count;
        }

        // Employee Advances & receivable ledger (inserted after Expenses for linked_expense_id FK,
        // and non-reversals flushed before reversals for reversed_entry_id self-FK safety)
        if (employeeAdvanceEntities.Count > 0)
        {
            await _db.Set<EmployeeAdvance>().AddRangeAsync(employeeAdvanceEntities, ct);
            counts["employee_advances"] = employeeAdvanceEntities.Count;
        }
        if (employeeAdvanceLedgerEntities.Count > 0)
        {
            var baseEntries = employeeAdvanceLedgerEntities.Where(e => !e.ReversedEntryId.HasValue).ToList();
            var reversalEntries = employeeAdvanceLedgerEntities.Where(e => e.ReversedEntryId.HasValue).ToList();
            if (baseEntries.Count > 0)
                await _db.Set<EmployeeAdvanceLedgerEntry>().AddRangeAsync(baseEntries, ct);
            if (reversalEntries.Count > 0)
            {
                await _db.SaveChangesAsync(ct);
                await _db.Set<EmployeeAdvanceLedgerEntry>().AddRangeAsync(reversalEntries, ct);
            }
            counts["employee_advance_ledger_entries"] = employeeAdvanceLedgerEntities.Count;
        }

        // Customer Savings accounts, append-only ledger (base before reversals), and gifts
        if (savingsAccountEntities.Count > 0)
        {
            await _db.Set<CustomerSavingsAccount>().AddRangeAsync(savingsAccountEntities, ct);
            counts["customer_savings_accounts"] = savingsAccountEntities.Count;
        }
        if (savingsLedgerEntities.Count > 0)
        {
            var baseSavings = savingsLedgerEntities.Where(e => !e.ReversedEntryId.HasValue).ToList();
            var reversalSavings = savingsLedgerEntities.Where(e => e.ReversedEntryId.HasValue).ToList();
            if (baseSavings.Count > 0)
                await _db.Set<CustomerSavingsLedgerEntry>().AddRangeAsync(baseSavings, ct);
            if (reversalSavings.Count > 0)
            {
                await _db.SaveChangesAsync(ct);
                await _db.Set<CustomerSavingsLedgerEntry>().AddRangeAsync(reversalSavings, ct);
            }
            counts["customer_savings_ledger_entries"] = savingsLedgerEntities.Count;
        }
        if (savingsGiftEntities.Count > 0)
        {
            await _db.Set<CustomerSavingsGift>().AddRangeAsync(savingsGiftEntities, ct);
            counts["customer_savings_gifts"] = savingsGiftEntities.Count;
        }

        // Liabilities
        if (liabilityDtos.Count > 0)
        {
            var liabilityEntities = liabilityDtos.Select(l => Liability.Rehydrate(
                l.Id, l.TenantId, l.Title, l.Type, l.LenderName, l.TotalPrincipal,
                l.DueDate, l.Status, l.Notes, l.CreatedAt
            )).ToList();
            await _db.Set<Liability>().AddRangeAsync(liabilityEntities, ct);
            counts["liabilities"] = liabilityEntities.Count;
        }

        // LiabilityPayments
        if (liabilityPaymentDtos.Count > 0)
        {
            var liabilityPaymentEntities = liabilityPaymentDtos.Select(lp => LiabilityPayment.Rehydrate(
                lp.Id, lp.TenantId, lp.LiabilityId, lp.Amount, lp.PaymentMode,
                lp.PaymentDate, lp.Notes, lp.CreatedAt, lp.DeviceId, lp.OperationId,
                lp.PaymentAccountId
            )).ToList();
            await _db.Set<LiabilityPayment>().AddRangeAsync(liabilityPaymentEntities, ct);
            counts["liability_payments"] = liabilityPaymentEntities.Count;
        }

        // Internal transfers (base before reversals), financial account ledger entries, daily cash sessions & events
        if (internalTransferEntities.Count > 0)
        {
            var baseTransfers = internalTransferEntities.Where(t => !t.ReversalOfTransferId.HasValue).ToList();
            var reversalTransfers = internalTransferEntities.Where(t => t.ReversalOfTransferId.HasValue).ToList();
            if (baseTransfers.Count > 0)
                await _db.Set<InternalTransfer>().AddRangeAsync(baseTransfers, ct);
            if (reversalTransfers.Count > 0)
            {
                await _db.SaveChangesAsync(ct);
                await _db.Set<InternalTransfer>().AddRangeAsync(reversalTransfers, ct);
            }
            counts["internal_transfers"] = internalTransferEntities.Count;
        }
        if (financialAccountLedgerEntities.Count > 0)
        {
            await _db.Set<FinancialAccountLedgerEntry>().AddRangeAsync(financialAccountLedgerEntities, ct);
            counts["financial_account_ledger_entries"] = financialAccountLedgerEntities.Count;
        }
        if (dailyCashSessionEntities.Count > 0)
        {
            await _db.Set<DailyCashSession>().AddRangeAsync(dailyCashSessionEntities, ct);
            counts["daily_cash_sessions"] = dailyCashSessionEntities.Count;
        }
        if (dailyCashSessionEventEntities.Count > 0)
        {
            await _db.Set<DailyCashSessionEvent>().AddRangeAsync(dailyCashSessionEventEntities, ct);
            counts["daily_cash_session_events"] = dailyCashSessionEventEntities.Count;
        }
        if (obSessionEntities.Count > 0)
        {
            await _db.Set<OpeningBalanceMigrationSession>().AddRangeAsync(obSessionEntities, ct);
            counts["opening_balance_sessions"] = obSessionEntities.Count;
        }
        if (obBatchEntities.Count > 0)
        {
            await _db.Set<OpeningBalanceBatch>().AddRangeAsync(obBatchEntities, ct);
            counts["opening_balance_batches"] = obBatchEntities.Count;
        }
        if (obLineEntities.Count > 0)
        {
            await _db.Set<OpeningBalanceStagedLine>().AddRangeAsync(obLineEntities, ct);
            counts["opening_balance_staged_lines"] = obLineEntities.Count;
        }
        if (obJournalEntities.Count > 0)
        {
            await _db.Set<OpeningBalanceJournalEntry>().AddRangeAsync(obJournalEntities, ct);
            counts["opening_balance_journal_entries"] = obJournalEntities.Count;
        }
        if (costPoolEntities.Count > 0)
        {
            await _db.Set<InventoryCostPool>().AddRangeAsync(costPoolEntities, ct);
            counts["inventory_cost_pools"] = costPoolEntities.Count;
        }
        if (costHistoryEntities.Count > 0)
        {
            await _db.Set<InventoryCostHistory>().AddRangeAsync(costHistoryEntities, ct);
            counts["inventory_cost_histories"] = costHistoryEntities.Count;
        }

        // Devices (already validated pre-delete)
        if (deviceEntities.Count > 0)
        {
            await _db.Set<Device>().AddRangeAsync(deviceEntities, ct);
            counts["devices"] = deviceEntities.Count;
        }

        // TenantEncryptionKeys (already validated pre-delete)
        if (encryptionKeyEntities.Count > 0)
        {
            await _db.Set<TenantEncryptionKey>().AddRangeAsync(encryptionKeyEntities, ct);
            counts["tenant_encryption_keys"] = encryptionKeyEntities.Count;
        }

        if (_cache is not null)
        {
            foreach (var affectedDeviceId in existingDeviceIds
                         .Concat(deviceEntities.Select(d => d.DeviceId))
                         .Distinct(StringComparer.Ordinal))
            {
                DeviceStatusCacheCoordinator.InvalidateAfterCommit(
                    _postCommit, _deviceCoordinator, _cache, tenantId, affectedDeviceId);
            }
        }

        // ClientDiagnosticReports (already validated pre-delete)
        if (diagEntities.Count > 0)
        {
            await _db.Set<ClientDiagnosticReport>().AddRangeAsync(diagEntities, ct);
            counts["client_diagnostic_reports"] = diagEntities.Count;
        }

        // Snapshot-verified IdempotencyKeys (post-backup keys wiped by delete_tenant_data_for_restore remain absent)
        if (idempotencyEntities.Count > 0)
        {
            await _db.Set<IdempotencyRecord>().AddRangeAsync(idempotencyEntities, ct);
            counts["idempotency_keys"] = idempotencyEntities.Count;
        }

        // InvoiceSequences (depends on Branches)
        if (sequenceDtos.Count > 0)
        {
            var sequenceEntities = sequenceDtos.Select(s => InvoiceSequence.Create(
                s.TenantId, s.BranchId, s.SeriesKey, s.LastSeq
            )).ToList();
            await _db.Set<InvoiceSequence>().AddRangeAsync(sequenceEntities, ct);
            counts["invoice_sequences"] = sequenceEntities.Count;
        }

        if (invoiceRangeEntities.Count > 0)
        {
            await _db.Set<InvoiceNumberRange>().AddRangeAsync(invoiceRangeEntities, ct);
            counts["invoice_number_ranges"] = invoiceRangeEntities.Count;
        }

        if (paymentVerificationEntities.Count > 0)
        {
            await _db.Set<PaymentVerification>().AddRangeAsync(paymentVerificationEntities, ct);
            counts["payment_verifications"] = paymentVerificationEntities.Count;
        }

        await _db.SaveChangesAsync(ct);
        return new ImportResultDto(true, counts, null);
    }

    private static List<T> DeserializeTable<T>(object? rawObjectOrArray)
    {
        if (rawObjectOrArray == null) return new List<T>();
        if (rawObjectOrArray is IEnumerable<T> typedList) return typedList.ToList();
        var json = JsonSerializer.Serialize(rawObjectOrArray);
        return JsonSerializer.Deserialize<List<T>>(json, JsonOpts) ?? new List<T>();
    }

    private static T? DeserializeSingle<T>(object? rawObject)
    {
        if (rawObject == null) return default;
        if (rawObject is T typed) return typed;
        var json = JsonSerializer.Serialize(rawObject);
        return JsonSerializer.Deserialize<T>(json, JsonOpts);
    }

    private static bool TryDeserializeTable<T>(
        object? rawObjectOrArray,
        out List<T> rows,
        out string? error,
        string errorCode = "idempotency_invalid_payload",
        string tableLabel = "Backup idempotency keys")
    {
        rows = new List<T>();
        error = null;
        if (rawObjectOrArray == null || rawObjectOrArray is JsonElement { ValueKind: JsonValueKind.Null })
            return true;

        if (rawObjectOrArray is IEnumerable<T?> typedList)
        {
            foreach (var item in typedList)
            {
                if (item is null)
                {
                    error = $"{errorCode}: {tableLabel} cannot contain null entries.";
                    return false;
                }
                rows.Add(item);
            }
            return true;
        }

        try
        {
            var json = JsonSerializer.Serialize(rawObjectOrArray);
            var parsed = JsonSerializer.Deserialize<List<T?>>(json, JsonOpts);
            if (parsed is null || parsed.Any(item => item is null))
            {
                error = $"{errorCode}: {tableLabel} must be a valid non-null array of objects.";
                return false;
            }
            rows = parsed!;
            return true;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            error = $"{errorCode}: {tableLabel} contain malformed row shapes.";
            return false;
        }
    }

    private sealed record RestoredSnapshotIds(
        HashSet<Guid> Products,
        Dictionary<long, Guid> AdjustmentProductByMovementId,
        HashSet<Guid> Purchases,
        HashSet<Guid> ImportBatches,
        HashSet<Guid> Transfers,
        HashSet<Guid> ReceivedTransfers,
        HashSet<Guid> TransferReceipts,
        HashSet<Guid> DispatchedTransfers,
        HashSet<Guid> ClosedDiscrepancyTransfers,
        HashSet<Guid> Sales,
        HashSet<Guid> VoidedSales,
        HashSet<Guid> RefundedSales,
        HashSet<(long MovementId, Guid SaleId)> SaleRefundMovements,
        HashSet<Guid> RefundLedgerSaleIds,
        HashSet<Guid> CustomerPayments,
        HashSet<Guid> CustomerAccountPayments,
        HashSet<Guid> CustomerPaymentAllocationBatches,
        HashSet<Guid> CustomerUdhaari,
        HashSet<Guid> CustomerUdhaariReversals,
        HashSet<Guid> ApprovalRequests,
        HashSet<Guid> PaymentReminders,
        HashSet<Guid> WasooliAssignments,
        HashSet<Guid> WasooliCollections,
        HashSet<Guid> WasooliDeposits,
        HashSet<Guid> VerifiedWasooliDeposits,
        HashSet<Guid> RejectedWasooliDeposits,
        HashSet<Guid> EmployeeAdvances,
        HashSet<Guid> EmployeeAdvanceLedgerEntries,
        HashSet<Guid> CustomerSavingsAccounts,
        HashSet<Guid> CustomerSavingsLedgerEntries,
        HashSet<Guid> CustomerSavingsGifts,
        HashSet<Guid> FinancialAccounts,
        HashSet<Guid> InternalTransfers,
        HashSet<Guid> DailyCashSessions,
        HashSet<Guid> Customers,
        HashSet<Guid> SupplierTransactions,
        HashSet<Guid> SupplierReturns,
        HashSet<Guid> Expenses,
        HashSet<Guid> Liabilities,
        HashSet<Guid> LiabilityPayments,
        HashSet<Guid> DiagnosticReports,
        Dictionary<Guid, TenantEncryptionKey> EncryptionKeysById,
        HashSet<Guid> StockCountSessions,
        HashSet<Guid> ReconciledStockCountSessions,
        HashSet<Guid> CancelledStockCountSessions,
        HashSet<Guid> ResolvedPendingStockDiscrepancies,
        HashSet<Guid> DocumentAttachments,
        HashSet<Guid> RemovedDocumentAttachments,
        HashSet<Guid> OpeningBalanceSessions,
        HashSet<Guid> CompletedOpeningBalanceSessions,
        HashSet<Guid> OpeningBalanceBatches,
        HashSet<Guid> PostedOpeningBalanceBatches,
        HashSet<Guid> CreditNotes,
        HashSet<Guid> DebitNotes,
        HashSet<Guid> DeliveryChallans,
        HashSet<Guid> PaymentReceipts,
        HashSet<Guid> InvoiceNumberRanges,
        HashSet<Guid> PaymentVerifications);

    private static bool TryParseMovementEffectIds(string? effectRef, out List<long> movementIds)
    {
        movementIds = new List<long>();
        if (string.IsNullOrWhiteSpace(effectRef) || !effectRef.StartsWith("mv:", StringComparison.Ordinal))
            return false;

        var rawList = effectRef["mv:".Length..];
        if (string.IsNullOrWhiteSpace(rawList))
            return false;

        foreach (var part in rawList.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!long.TryParse(part, out var id) || id <= 0)
                return false;
            movementIds.Add(id);
        }

        return movementIds.Count > 0;
    }

    private static bool ReferencesRestoredSnapshot(IdempotencyRecord record, RestoredSnapshotIds ids)
    {
        if (string.IsNullOrWhiteSpace(record.ResponseBodyJson))
            return false;

        try
        {
            using var doc = JsonDocument.Parse(record.ResponseBodyJson);
            var root = doc.RootElement;
            var endpoint = record.Endpoint;

            if (endpoint == "expenses.create")
                return TryReadGuidValue(root, out var expId) && ids.Expenses.Contains(expId);

            if (endpoint == "liabilities.create")
                return TryReadGuidValue(root, out var liabId) && ids.Liabilities.Contains(liabId);

            if (TryExtractSuffixGuid(endpoint, "liabilities.repayment:", out var repayLiabId))
                return ids.Liabilities.Contains(repayLiabId) && TryReadGuidValue(root, out var payId) && ids.LiabilityPayments.Contains(payId);

            if (TryExtractSuffixGuid(endpoint, "inventory.adjust:", out var adjProdId))
            {
                return ids.Products.Contains(adjProdId)
                    && TryParseMovementEffectIds(record.EffectRef, out var adjMvIds)
                    && adjMvIds.All(id => ids.AdjustmentProductByMovementId.TryGetValue(id, out var movedProdId) && movedProdId == adjProdId);
            }

            if (endpoint == "inventory.transfer_out")
                return TryReadGuidValue(root, out var trOutId) && ids.Transfers.Contains(trOutId);

            if (endpoint == "inventory.counts.create")
                return TryReadGuidProperty(root, "id", out var scId) && ids.StockCountSessions.Contains(scId);

            if (TryExtractSuffixGuid(endpoint, "inventory.counts.lines:", out var scLinesId))
                return ids.StockCountSessions.Contains(scLinesId);

            if (TryExtractSuffixGuid(endpoint, "inventory.counts.reconcile:", out var scRecId))
                return ids.ReconciledStockCountSessions.Contains(scRecId);

            if (TryExtractSuffixGuid(endpoint, "inventory.counts.cancel:", out var scCanId))
                return ids.CancelledStockCountSessions.Contains(scCanId);

            if (TryExtractSuffixGuid(endpoint, "inventory.discrepancies.resolve:", out var discResId))
                return ids.ResolvedPendingStockDiscrepancies.Contains(discResId);

            if (TryExtractSuffixGuid(endpoint, "inventory.transfer_receive:", out var trRecvId))
            {
                if (TryReadGuidProperty(root, "receiptId", out var receiptId))
                    return ids.TransferReceipts.Contains(receiptId);
                return ids.ReceivedTransfers.Contains(trRecvId);
            }

            if (TryExtractSuffixGuid(endpoint, "inventory.transfer_dispatch:", out var trDispId))
                return ids.DispatchedTransfers.Contains(trDispId);

            if (TryExtractSuffixGuid(endpoint, "inventory.transfer_close_discrepancy:", out var trCloseId))
                return ids.ClosedDiscrepancyTransfers.Contains(trCloseId);

            if (endpoint == "purchases.stock_in")
                return TryReadGuidProperty(root, "purchaseId", out var purId) && ids.Purchases.Contains(purId);

            if (TryExtractSuffixGuid(endpoint, "imports.supplier_invoice:", out _))
                return TryReadGuidProperty(root, "importBatchId", out var batchId) && ids.ImportBatches.Contains(batchId);

            if (endpoint == "pos.checkout")
                return TryReadGuidProperty(root, "saleId", out var saleId) && ids.Sales.Contains(saleId);

            if (TryExtractSuffixGuid(endpoint, "pos.estimate.convert:", out _))
                return (TryReadGuidProperty(root, "newSaleId", out var convSaleId) || TryReadGuidProperty(root, "saleId", out convSaleId))
                    && ids.Sales.Contains(convSaleId);

            if (TryExtractSuffixGuid(endpoint, "sales.payment:", out var paySaleId))
            {
                if (!ids.Sales.Contains(paySaleId))
                    return false;

                if (string.Equals(record.RequestHash, "__ABORTED__", StringComparison.Ordinal))
                    return true;

                return TryReadGuidProperty(root, "paymentId", out var cpId) && ids.CustomerPayments.Contains(cpId);
            }

            if (TryExtractSuffixGuid(endpoint, "customers.payment:", out var payCustId))
                return ids.Customers.Contains(payCustId)
                    && TryReadGuidProperty(root, "paymentId", out var capId)
                    && ids.CustomerAccountPayments.Contains(capId);

            if (TryExtractSuffixGuid(endpoint, "customers.payment.allocate:", out var allocPayId))
                return ids.CustomerAccountPayments.Contains(allocPayId)
                    && (!TryReadGuidProperty(root, "allocationBatchId", out var abId) || ids.CustomerPaymentAllocationBatches.Contains(abId));

            if (TryExtractSuffixGuid(endpoint, "customers.payment.allocate_fifo:", out var fifoPayId))
                return ids.CustomerAccountPayments.Contains(fifoPayId)
                    && (!TryReadGuidProperty(root, "allocationBatchId", out var fabId) || ids.CustomerPaymentAllocationBatches.Contains(fabId));

            if (TryExtractSuffixGuid(endpoint, "customers.payment.allocate_all_fifo:", out var allFifoCustId))
                return ids.Customers.Contains(allFifoCustId)
                    && (!TryReadGuidProperty(root, "allocationBatchId", out var afabId) || ids.CustomerPaymentAllocationBatches.Contains(afabId));

            if (TryExtractSuffixGuid(endpoint, "sales.refund:", out var refSaleId))
            {
                return ids.Sales.Contains(refSaleId)
                    && (ids.RefundedSales.Contains(refSaleId)
                        || (TryParseMovementEffectIds(record.EffectRef, out var refMvIds)
                            && refMvIds.All(id => ids.SaleRefundMovements.Contains((id, refSaleId))))
                        || (string.IsNullOrEmpty(record.EffectRef) && ids.RefundLedgerSaleIds.Contains(refSaleId)));
            }

            if (TryExtractSuffixGuid(endpoint, "sales.void:", out var voidSaleId))
                return ids.VoidedSales.Contains(voidSaleId);

            if (endpoint == "sales.set_due_date")
                return TryReadGuidProperty(root, "saleId", out var dueSaleId) && ids.Sales.Contains(dueSaleId);

            if (endpoint == "customers.log_payment_reminder")
                return TryReadGuidProperty(root, "id", out var remId) && ids.PaymentReminders.Contains(remId);

            if (endpoint == "customers.create_udhaari")
            {
                if (TryReadPropertyIgnoreCase(root, "udhaari", out var udhObj)
                    && udhObj.ValueKind == JsonValueKind.Object)
                {
                    return TryReadGuidProperty(udhObj, "id", out var udhId)
                        && ids.CustomerUdhaari.Contains(udhId);
                }
                return TryReadGuidProperty(root, "approvalRequestId", out var apprId)
                    && ids.ApprovalRequests.Contains(apprId);
            }

            if (endpoint == "customers.reverse_udhaari")
                return TryReadGuidProperty(root, "id", out var revId) && ids.CustomerUdhaariReversals.Contains(revId);

            if (endpoint.StartsWith("wasooli.assignments.create:", StringComparison.Ordinal))
            {
                if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0)
                    return false;
                foreach (var item in root.EnumerateArray())
                {
                    if (!TryReadGuidProperty(item, "id", out var assignId) || !ids.WasooliAssignments.Contains(assignId))
                        return false;
                }
                return true;
            }

            if (endpoint == "wasooli.collections.record" || endpoint == "wasooli.collections.direct_entry")
                return TryReadGuidProperty(root, "collectionId", out var wcId) && ids.WasooliCollections.Contains(wcId);

            if (endpoint == "wasooli.deposits.submit")
                return TryReadGuidProperty(root, "id", out var wdId) && ids.WasooliDeposits.Contains(wdId);

            if (endpoint.StartsWith("wasooli.deposits.verify:", StringComparison.Ordinal))
                return TryReadGuidProperty(root, "id", out var vwdId) && ids.VerifiedWasooliDeposits.Contains(vwdId);

            if (endpoint.StartsWith("wasooli.deposits.reject:", StringComparison.Ordinal))
                return TryReadGuidProperty(root, "id", out var rwdId) && ids.RejectedWasooliDeposits.Contains(rwdId);

            if (endpoint == "employee-advances.create" || endpoint == "employee-advances.cancel")
                return TryReadGuidProperty(root, "id", out var eaId) && ids.EmployeeAdvances.Contains(eaId);

            if (endpoint == "employee-advances.disburse"
                || endpoint == "employee-advances.repay"
                || endpoint == "employee-advances.reverse-entry")
            {
                if (!TryReadPropertyIgnoreCase(root, "advance", out var advObj)
                    || advObj.ValueKind != JsonValueKind.Object
                    || !TryReadGuidProperty(advObj, "id", out var advId)
                    || !ids.EmployeeAdvances.Contains(advId))
                {
                    return false;
                }

                if (!TryReadPropertyIgnoreCase(root, "entries", out var entriesArr)
                    || entriesArr.ValueKind != JsonValueKind.Array)
                {
                    return false;
                }

                foreach (var item in entriesArr.EnumerateArray())
                {
                    if (!TryReadGuidProperty(item, "id", out var entryId)
                        || !ids.EmployeeAdvanceLedgerEntries.Contains(entryId))
                    {
                        return false;
                    }
                }
                return true;
            }

            if (TryExtractSuffixGuid(endpoint, "suppliers.return:", out _))
                return TryReadGuidProperty(root, "returnId", out var retId) && ids.SupplierReturns.Contains(retId);

            if (TryExtractSuffixGuid(endpoint, "suppliers.transaction:", out _))
                return TryReadGuidValue(root, out var stId) && ids.SupplierTransactions.Contains(stId);

            if (endpoint == "diagnostics.client_errors")
            {
                if (!TryReadPropertyIgnoreCase(root, "reportIds", out var arr) || arr.ValueKind != JsonValueKind.Array || arr.GetArrayLength() == 0)
                    return false;
                foreach (var item in arr.EnumerateArray())
                {
                    if (!TryReadGuidValue(item, out var reportId) || !ids.DiagnosticReports.Contains(reportId))
                        return false;
                }
                return true;
            }

            if (endpoint == "security.keys.rotate")
                return TryReadGuidProperty(root, "id", out var rotKeyId) && ids.EncryptionKeysById.ContainsKey(rotKeyId);

            if (endpoint == "sync.invoice_range.allocate")
                return TryReadGuidProperty(root, "id", out var rangeId) && ids.InvoiceNumberRanges.Contains(rangeId);

            if (TryExtractSuffixGuid(endpoint, "payment_verification.verify:", out var verId))
                return ids.PaymentVerifications.Contains(verId) && TryReadGuidProperty(root, "id", out var retVerId) && retVerId == verId;

            if (TryExtractSuffixGuid(endpoint, "payment_verification.flag:", out var flagVerId))
                return ids.PaymentVerifications.Contains(flagVerId) && TryReadGuidProperty(root, "id", out var retFlagId) && retFlagId == flagVerId;

            if (endpoint == "security.keys.recovery.configure")
                return TryReadGuidProperty(root, "id", out var recKeyId)
                    && ids.EncryptionKeysById.TryGetValue(recKeyId, out var recKey)
                    && recKey.HasRecoveryWrapping;

            if (endpoint.StartsWith("security.keys.revoke:", StringComparison.Ordinal))
            {
                if (!TryReadPropertyIgnoreCase(root, "revokedKey", out var revEl)
                    || revEl.ValueKind != JsonValueKind.Object
                    || !TryReadGuidProperty(revEl, "id", out var revKeyId)
                    || !ids.EncryptionKeysById.TryGetValue(revKeyId, out var revKey)
                    || revKey.Status != EncryptionKeyStatus.Revoked)
                {
                    return false;
                }

                if (TryReadPropertyIgnoreCase(root, "replacementActiveKey", out var repEl)
                    && repEl.ValueKind == JsonValueKind.Object)
                {
                    return TryReadGuidProperty(repEl, "id", out var repKeyId)
                        && ids.EncryptionKeysById.ContainsKey(repKeyId);
                }

                return true;
            }

            if (endpoint is "documents.upload" or "documents.archive" or "documents.replace")
                return TryReadGuidProperty(root, "id", out var docId) && ids.DocumentAttachments.Contains(docId);

            if (endpoint == "documents.remove")
                return TryReadGuidProperty(root, "id", out var remDocId) && ids.RemovedDocumentAttachments.Contains(remDocId);

            if (endpoint is "savings.enroll" or "savings.close")
                return TryReadGuidProperty(root, "id", out var saId) && ids.CustomerSavingsAccounts.Contains(saId);

            if (endpoint == "cash.accounts.create")
                return TryReadGuidProperty(root, "id", out var faId) && ids.FinancialAccounts.Contains(faId);

            if (endpoint == "cash.transfers.create" || endpoint.StartsWith("cash.transfers.reverse:", StringComparison.Ordinal))
                return TryReadGuidProperty(root, "id", out var trId) && ids.InternalTransfers.Contains(trId);

            if (endpoint == "opening_balances.session.configure")
                return TryReadGuidProperty(root, "id", out var obSessId) && ids.OpeningBalanceSessions.Contains(obSessId);

            if (endpoint == "opening_balances.batch.stage")
                return TryReadPropertyIgnoreCase(root, "summary", out var obSum)
                    && obSum.ValueKind == JsonValueKind.Object
                    && TryReadGuidProperty(obSum, "id", out var obBatchId)
                    && ids.OpeningBalanceBatches.Contains(obBatchId);

            if (endpoint == "opening_balances.batch.commit")
                return TryReadPropertyIgnoreCase(root, "summary", out var obCommitSum)
                    && obCommitSum.ValueKind == JsonValueKind.Object
                    && TryReadGuidProperty(obCommitSum, "id", out var obPostedId)
                    && ids.PostedOpeningBalanceBatches.Contains(obPostedId);

            if (endpoint == "opening_balances.sign_off")
                return TryReadGuidProperty(root, "sessionId", out var obSignedSessId)
                    && ids.CompletedOpeningBalanceSessions.Contains(obSignedSessId);

            if (endpoint == "cash.sessions.open"
                || endpoint.StartsWith("cash.sessions.submit:", StringComparison.Ordinal)
                || endpoint.StartsWith("cash.sessions.approve:", StringComparison.Ordinal)
                || endpoint.StartsWith("cash.sessions.reject:", StringComparison.Ordinal)
                || endpoint.StartsWith("cash.sessions.reopen:", StringComparison.Ordinal))
            {
                return TryReadGuidProperty(root, "id", out var csId) && ids.DailyCashSessions.Contains(csId);
            }

            if (endpoint == "savings.gift")
                return TryReadGuidProperty(root, "id", out var sgId) && ids.CustomerSavingsGifts.Contains(sgId);

            if (endpoint is "savings.deposit" or "savings.bonus" or "savings.withdraw")
            {
                if (!TryReadPropertyIgnoreCase(root, "account", out var accObj)
                    || accObj.ValueKind != JsonValueKind.Object
                    || !TryReadGuidProperty(accObj, "id", out var saId)
                    || !ids.CustomerSavingsAccounts.Contains(saId))
                {
                    return false;
                }
                if (!TryReadPropertyIgnoreCase(root, "entries", out var entriesArr)
                    || entriesArr.ValueKind != JsonValueKind.Array
                    || entriesArr.GetArrayLength() == 0)
                {
                    return false;
                }
                foreach (var item in entriesArr.EnumerateArray())
                {
                    if (!TryReadGuidProperty(item, "id", out var entryId)
                        || !ids.CustomerSavingsLedgerEntries.Contains(entryId))
                    {
                        return false;
                    }
                }
                return true;
            }

            if (endpoint == "savings.transfer")
            {
                if (!TryReadPropertyIgnoreCase(root, "fromAccount", out var fromObj)
                    || fromObj.ValueKind != JsonValueKind.Object
                    || !TryReadGuidProperty(fromObj, "id", out var fromAccId)
                    || !ids.CustomerSavingsAccounts.Contains(fromAccId)
                    || !TryReadPropertyIgnoreCase(root, "toAccount", out var toObj)
                    || toObj.ValueKind != JsonValueKind.Object
                    || !TryReadGuidProperty(toObj, "id", out var toAccId)
                    || !ids.CustomerSavingsAccounts.Contains(toAccId)
                    || !TryReadPropertyIgnoreCase(root, "entries", out var entriesArr)
                    || entriesArr.ValueKind != JsonValueKind.Array
                    || entriesArr.GetArrayLength() != 2)
                {
                    return false;
                }
                foreach (var item in entriesArr.EnumerateArray())
                {
                    if (!TryReadGuidProperty(item, "id", out var entryId)
                        || !ids.CustomerSavingsLedgerEntries.Contains(entryId))
                    {
                        return false;
                    }
                }
                return true;
            }

            if (endpoint == "savings.settle-udhaar")
            {
                return TryReadPropertyIgnoreCase(root, "account", out var accObj)
                    && accObj.ValueKind == JsonValueKind.Object
                    && TryReadGuidProperty(accObj, "id", out var saId)
                    && ids.CustomerSavingsAccounts.Contains(saId)
                    && TryReadPropertyIgnoreCase(root, "entry", out var entryObj)
                    && entryObj.ValueKind == JsonValueKind.Object
                    && TryReadGuidProperty(entryObj, "id", out var entryId)
                    && ids.CustomerSavingsLedgerEntries.Contains(entryId);
            }

            if (endpoint == "savings.policy.update")
                return true;

            if (endpoint == "savings.special-price.set")
                return TryReadGuidProperty(root, "productId", out var spProdId) && ids.Products.Contains(spProdId);

            return false;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryExtractSuffixGuid(string endpoint, string prefix, out Guid id)
    {
        id = Guid.Empty;
        if (!endpoint.StartsWith(prefix, StringComparison.Ordinal))
            return false;
        return Guid.TryParse(endpoint[prefix.Length..], out id);
    }

    private static bool TryReadGuidValue(JsonElement el, out Guid id)
    {
        id = Guid.Empty;
        return el.ValueKind == JsonValueKind.String && Guid.TryParse(el.GetString(), out id);
    }

    private static bool TryReadGuidProperty(JsonElement obj, string propertyName, out Guid id)
    {
        id = Guid.Empty;
        return TryReadPropertyIgnoreCase(obj, propertyName, out var prop) && TryReadGuidValue(prop, out id);
    }

    private static bool TryReadPropertyIgnoreCase(JsonElement obj, string propertyName, out JsonElement value)
    {
        value = default;
        if (obj.ValueKind != JsonValueKind.Object)
            return false;
        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, propertyName, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }
        return false;
    }

    private static string? NormalizeLegacyExpenseCategoryName(string? rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
            return null;

        var cleaned = new System.Text.StringBuilder(Math.Min(rawName.Length, ExpenseCategory.MaxNameLength));
        var started = false;

        foreach (var ch in rawName)
        {
            if (char.IsControl(ch))
                continue;

            if (!started)
            {
                if (char.IsWhiteSpace(ch))
                    continue;
                started = true;
            }

            if (char.IsHighSurrogate(ch))
            {
                if (cleaned.Length + 2 > ExpenseCategory.MaxNameLength)
                    break;
                cleaned.Append(ch);
                continue;
            }

            if (char.IsLowSurrogate(ch))
            {
                if (cleaned.Length == 0 || !char.IsHighSurrogate(cleaned[^1]))
                    continue;
                cleaned.Append(ch);
                continue;
            }

            if (cleaned.Length + 1 > ExpenseCategory.MaxNameLength)
                break;

            cleaned.Append(ch);
        }

        // Guard against a trailing dangling high surrogate and trim trailing whitespace after truncation.
        if (cleaned.Length > 0 && char.IsHighSurrogate(cleaned[^1]))
            cleaned.Length--;

        var result = cleaned.ToString().Trim();
        return result.Length == 0 ? null : result;
    }
}
