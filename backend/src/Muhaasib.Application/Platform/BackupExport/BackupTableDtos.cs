using System.Text.Json.Serialization;

namespace Muhaasib.Application.Platform.BackupExport;

public record BackupTenantDto(
    Guid Id,
    string Name,
    string Subdomain,
    bool IsActive,
    string Timezone,
    string FeaturesJson,
    DateTimeOffset CreatedAt
);

public record BackupBranchDto(
    Guid Id,
    Guid TenantId,
    string Code,
    string Name,
    string? Address,
    string? Phone,
    string? Email,
    string? Gstin,
    bool IsActive,
    DateTimeOffset CreatedAt,
    string LocationType = "Shop",
    bool MaintainsCashBalance = true,
    bool HoldsInventory = true,
    Guid? LocationTypeId = null
);

public record BackupSettingDto(
    Guid TenantId,
    Guid? BranchId,
    string Key,
    string ValueJson
);

public record BackupUserDto(
    Guid Id,
    Guid TenantId,
    string Email,
    [property: JsonPropertyName("password_hash")]
    string PasswordHash,
    string DisplayName,
    int TokenVersion,
    bool IsActive,
    DateTimeOffset CreatedAt
)
{
    [JsonPropertyName("passwordHash")]
    public string PasswordHashAlias => PasswordHash;
}

public record BackupRoleDto(
    Guid Id,
    Guid TenantId,
    string Name,
    bool IsOwner = false
);

public record BackupRolePermissionDto(
    Guid RoleId,
    string PermissionCode
);

public record BackupUserBranchDto(
    Guid UserId,
    Guid BranchId,
    bool IsDefault
);

public record BackupUserRoleAssignmentDto(
    Guid UserId,
    Guid RoleId,
    Guid? BranchId
);

public record BackupProductDto(
    Guid Id,
    Guid TenantId,
    string Name,
    string? Category,
    decimal SellPrice,
    decimal PurchasePrice,
    decimal GstRate,
    bool IsTaxable,
    string? HsnCode,
    string? Description,
    bool IsActive,
    DateTimeOffset CreatedAt,
    bool IsSerialized = false,
    int? WarrantyMonths = null,
    bool RequiresSerialForWarranty = true,
    decimal? SavingsSpecialPrice = null,
    string UnitOfMeasure = "pcs",
    bool AllowDecimalQty = false,
    string? SecondaryUnitOfMeasure = null,
    decimal? SecondaryToBaseFactor = null,
    decimal? Mrp = null,
    decimal? ExchangePrice = null,
    Guid? CategoryId = null
);

public record BackupBranchInventoryDto(
    Guid Id,
    Guid TenantId,
    Guid BranchId,
    Guid ProductId,
    decimal StockQty,
    decimal CostPrice,
    decimal? SellPriceOverride,
    decimal LowStockThreshold,
    decimal InTransitQty = 0,
    decimal DamagedQty = 0,
    Guid? ProductVariantId = null
);

public record BackupPurchaseInvoiceDto(
    Guid Id,
    Guid TenantId,
    Guid BranchId,
    Guid? SupplierId,
    string? SupplierName,
    string? SupplierPhone,
    string? SupplierAddress,
    string? SupplierGstin,
    string? SellerName,
    string? SellerPhone,
    string? SellerAddress,
    string? SupplierInvoiceNo,
    string? NormalizedSupplierInvoiceNo,
    string FinancialYear,
    DateOnly PurchaseDate,
    string DocumentClassification,
    string? PlaceOfSupplyStateCode,
    bool IsInterState,
    Guid? ImportBatchId,
    decimal Subtotal,
    decimal LineDiscountTotal,
    decimal Freight,
    decimal PurchaseDiscount,
    decimal NonCreditableTax,
    decimal OtherAdjustments,
    decimal CreditableTaxTotal,
    decimal LineNonCreditableTaxTotal,
    decimal NonCreditableTaxTotal,
    decimal TotalTax,
    decimal TotalCgst,
    decimal TotalSgst,
    decimal TotalIgst,
    decimal TotalLandedCost,
    decimal TotalAmount,
    decimal? PrintedBillTotal,
    decimal? RoundOffVariance,
    decimal AmountPaid,
    decimal OutstandingAmount,
    string PaymentMode,
    Guid? PaymentAccountId,
    Guid? SupplierPaymentApprovalRequestId,
    Guid? ReclassifiedByUserId,
    DateTimeOffset? ReclassifiedAt,
    string? ReclassificationReason,
    Guid? DuplicateOverrideByUserId,
    DateTimeOffset? DuplicateOverrideAt,
    string? DuplicateOverrideReason,
    Guid CreatedBy,
    DateTimeOffset CreatedAt,
    string? DeviceId = null,
    string? OperationId = null,
    Guid? SourceExtractionDraftId = null,
    Guid? SourceAttachmentId = null
);

public record BackupPurchaseExtractionDraftDto(
    Guid Id,
    Guid TenantId,
    Guid BranchId,
    Guid SourceAttachmentId,
    string ExtractionSource,
    string ExtractionEngine,
    string? ExtractionEngineVersion,
    bool OnDeviceProcessed,
    string Status,
    string ExtractedPayloadJson,
    string? ReviewedPayloadJson,
    string? RawOcrText,
    string? SupplierInvoiceNo,
    string? SupplierName,
    DateOnly? PurchaseDate,
    int LineCount,
    int UncertainLineCount,
    int UnmatchedLineCount,
    bool HasUncertainMatches,
    bool AllUncertainLinesResolved,
    decimal? ComputedTotalAmount,
    Guid CreatedByUserId,
    string? CreatedByDeviceId,
    string? OperationId,
    DateTimeOffset CreatedAt,
    Guid? ReviewedByUserId,
    string? ReviewedByDeviceId,
    DateTimeOffset? ReviewedAt,
    Guid? ConfirmedByUserId,
    string? ConfirmedByDeviceId,
    DateTimeOffset? ConfirmedAt,
    Guid? PostedPurchaseInvoiceId,
    Guid? RejectedByUserId,
    string? RejectedByDeviceId,
    DateTimeOffset? RejectedAt,
    string? RejectionReason
);

public record BackupPurchaseDto(
    Guid Id,
    Guid TenantId,
    Guid BranchId,
    Guid ProductId,
    decimal Qty,
    decimal PurchaseRate,
    Guid? SupplierId,
    string? SupplierName,
    string? SupplierPhone,
    string? SupplierAddress,
    string? SellerName,
    string? SellerPhone,
    string? SellerAddress,
    string? SupplierInvoiceNo,
    Guid? ImportBatchId,
    DateOnly PurchaseDate,
    Guid CreatedBy,
    DateTimeOffset CreatedAt,
    string? DeviceId = null,
    string? OperationId = null,
    decimal? TotalAmount = null,
    decimal? AmountPaid = null,
    decimal? OutstandingAmount = null,
    string? PaymentMode = null,
    Guid? PaymentAccountId = null,
    string? DocumentClassification = null,
    Guid? ReclassifiedByUserId = null,
    DateTimeOffset? ReclassifiedAt = null,
    string? ReclassificationReason = null,
    Guid? SupplierPaymentApprovalRequestId = null,
    Guid? PurchaseInvoiceId = null,
    int LineNumber = 1,
    Guid? ProductVariantId = null,
    decimal LineDiscount = 0m,
    decimal? LineSubtotal = null,
    string? HsnCode = null,
    decimal GstRate = 0m,
    bool IsTaxCreditable = true,
    decimal Cgst = 0m,
    decimal Sgst = 0m,
    decimal Igst = 0m,
    decimal CreditableTax = 0m,
    decimal LineNonCreditableTax = 0m,
    decimal? AllocatedNonCreditableTax = null,
    decimal Freight = 0m,
    decimal PurchaseDiscount = 0m,
    decimal NonCreditableTax = 0m,
    decimal OtherAdjustments = 0m,
    decimal? TotalLandedCost = null,
    decimal? RecognizedUnitCost = null
);

public record BackupInventoryImeiDto(
    Guid Id,
    Guid TenantId,
    Guid BranchId,
    Guid ProductId,
    Guid? PurchaseId,
    string Imei,
    string Status,
    Guid? SaleId,
    Guid? SaleItemId,
    Guid? ReturnId,
    DateOnly? PurchaseDate,
    decimal? PurchasePrice,
    DateTimeOffset CreatedAt
);

public record BackupInventoryMovementDto(
    long Id,
    Guid TenantId,
    Guid BranchId,
    Guid ProductId,
    Guid? ImeiId,
    string MovementType,
    decimal QtyDelta,
    decimal UnitCost,
    string RefType,
    string RefId,
    DateTimeOffset CreatedAt,
    Guid? CreatedBy,
    string? DeviceId = null,
    string? OperationId = null
);

public record BackupSaleDto(
    Guid Id,
    Guid TenantId,
    Guid BranchId,
    string InvoiceNumber,
    string InvoiceType,
    DateTimeOffset SaleDate,
    Guid? CustomerId,
    string? CustomerName,
    string? CustomerGstin,
    decimal TotalTaxable,
    decimal TotalCgst,
    decimal TotalSgst,
    decimal GrandTotal,
    decimal Discount,
    decimal AmountPaid,
    string Status,
    string? PaymentMode,
    string? GiftDetailsJson,
    string? Description,
    string? Irn,
    string? IrnAckNo,
    string? IrnQrData,
    Guid CreatedBy,
    DateTimeOffset CreatedAt,
    Guid? ConvertedFromEstimateId,
    Guid? LinkedTaxInvoiceId,
    string? DeviceId = null,
    string? OperationId = null,
    Guid? CreditLimitApprovalRequestId = null,
    DateOnly? DueDate = null,
    decimal SavingsBenefitDiscountAmount = 0m,
    decimal SavingsBenefitPercent = 0m,
    Guid? SavingsStackOverrideApprovalRequestId = null,
    decimal TotalIgst = 0m,
    string? PlaceOfSupplyStateCode = null
);

public record BackupSaleItemDto(
    Guid Id,
    Guid TenantId,
    Guid SaleId,
    Guid? ProductId,
    string ItemName,
    string Category,
    decimal Qty,
    decimal PricePerUnit,
    decimal? PurchasePriceSnapshot,
    string? HsnSnapshot,
    bool IsGift,
    decimal Taxable,
    decimal Cgst,
    decimal Sgst,
    string? Imei,
    string SerialStatus = "NotRequired",
    decimal? ListPricePerUnit = null,
    decimal DiscountAmount = 0m,
    decimal DiscountPercent = 0m,
    bool IsSavingsSpecialPriceApplied = false,
    decimal? SavingsSpecialPriceSnapshot = null,
    string UnitOfMeasureSnapshot = "pcs",
    decimal? EnteredQty = null,
    string? EnteredUnit = null,
    decimal Igst = 0m,
    decimal GstRateSnapshot = 0m
);

public record BackupWarrantyRegistrationDto(
    Guid Id,
    Guid TenantId,
    Guid BranchId,
    Guid SaleId,
    Guid SaleItemId,
    int UnitIndex,
    Guid ProductId,
    Guid? ProductVariantId,
    Guid? CustomerId,
    string? CustomerNameSnapshot,
    Guid? InventoryImeiId,
    string? SerialNumber,
    string SerialStatus,
    string WarrantyStatus,
    int? WarrantyMonths,
    bool RequiresSerialForWarranty,
    DateOnly? WarrantyStartDate,
    DateOnly? WarrantyEndDate,
    Guid? SerialRegisteredByUserId,
    DateTimeOffset? SerialRegisteredAt,
    Guid? WarrantyActivatedByUserId,
    DateTimeOffset? WarrantyActivatedAt,
    Guid? LastUpdatedByUserId,
    DateTimeOffset LastUpdatedAt,
    DateTimeOffset CreatedAt
);

public record BackupCustomerPaymentDto(
    Guid Id,
    Guid TenantId,
    Guid SaleId,
    decimal Amount,
    string PaymentMode,
    DateOnly PaymentDate,
    Guid ReceivedBy,
    DateTimeOffset CreatedAt,
    string? DeviceId = null,
    string? OperationId = null,
    string? IdempotencyKey = null,
    Guid? PaymentAccountId = null
);

public record BackupCustomerAccountPaymentDto(
    Guid Id,
    Guid TenantId,
    Guid CustomerId,
    Guid BranchId,
    decimal Amount,
    string PaymentMode,
    DateOnly PaymentDate,
    string? Reference,
    string? Notes,
    Guid ReceivedBy,
    DateTimeOffset CreatedAt,
    string? DeviceId = null,
    string? OperationId = null,
    string? IdempotencyKey = null,
    Guid? PaymentAccountId = null
);

public record BackupCustomerPaymentAllocationDto(
    Guid Id,
    Guid TenantId,
    Guid CustomerId,
    Guid CustomerAccountPaymentId,
    Guid? SaleId,
    Guid SourceBranchId,
    Guid TargetBranchId,
    Guid AllocationBatchId,
    decimal Amount,
    string AllocationType,
    DateOnly AllocationDate,
    Guid AllocatedBy,
    string? Notes,
    DateTimeOffset CreatedAt,
    string? DeviceId = null,
    string? OperationId = null,
    string? IdempotencyKey = null,
    Guid? CustomerUdhaariId = null
);

public record BackupCustomerPaymentAllocationReversalDto(
    Guid Id,
    Guid TenantId,
    Guid CustomerId,
    Guid CustomerPaymentAllocationId,
    Guid CustomerAccountPaymentId,
    Guid? SaleId,
    Guid SourceBranchId,
    Guid TargetBranchId,
    decimal Amount,
    DateOnly ReversalDate,
    string Reason,
    Guid? ReversedBy,
    DateTimeOffset CreatedAt,
    Guid? CustomerUdhaariId = null
);

public record BackupPaymentReminderDto(
    Guid Id,
    Guid TenantId,
    Guid CustomerId,
    Guid? BranchId,
    Guid? SaleId,
    string Channel,
    decimal AmountDueSnapshot,
    DateOnly? DueDateSnapshot,
    string? Notes,
    Guid SentByUserId,
    DateOnly SentDate,
    DateTimeOffset SentAt,
    string? DeviceId = null,
    string? OperationId = null,
    string? IdempotencyKey = null,
    Guid? CustomerUdhaariId = null
);

public record BackupCustomerUdhaariDto(
    Guid Id,
    Guid TenantId,
    Guid BranchId,
    Guid CustomerId,
    string UdhaariNumber,
    string UdhaariType,
    decimal Amount,
    DateOnly EntryDate,
    DateOnly? DueDate,
    string Notes,
    string? Reference,
    string? PaymentMode,
    Guid? PaymentAccountId,
    Guid? ApprovalRequestId,
    bool CreditLimitApprovalOverride,
    Guid CreatedBy,
    DateTimeOffset CreatedAt,
    string? DeviceId = null,
    string? OperationId = null,
    string? IdempotencyKey = null
);

public record BackupCustomerUdhaariReversalDto(
    Guid Id,
    Guid TenantId,
    Guid BranchId,
    Guid CustomerId,
    Guid CustomerUdhaariId,
    decimal Amount,
    DateOnly ReversalDate,
    string Reason,
    Guid? PaymentAccountId,
    Guid ReversedBy,
    DateTimeOffset ReversedAt,
    string? DeviceId = null,
    string? OperationId = null,
    string? IdempotencyKey = null
);

public record BackupCustomerDto(
    Guid Id,
    Guid TenantId,
    string Name,
    string? Phone,
    string? Gstin,
    decimal TotalPurchases,
    decimal? CreditLimit,
    DateTimeOffset CreatedAt,
    string? Address = null,
    IReadOnlyList<string>? Labels = null,
    string? CreditLimitBreachMode = null
);

public record BackupCustomerLedgerEntryDto(
    long Id,
    Guid TenantId,
    Guid CustomerId,
    Guid? SaleId,
    string EntryType,
    decimal Debit,
    decimal Credit,
    Guid? BranchId,
    DateOnly EntryDate,
    string? RefId,
    DateTimeOffset CreatedAt,
    Guid? CustomerUdhaariId = null
);

public record BackupSupplierDto(
    Guid Id,
    Guid TenantId,
    string Name,
    string? Phone,
    string? Address,
    string? BrandOrCategory,
    string? Notes,
    DateTimeOffset CreatedAt,
    string? Gstin = null
);

public record BackupSupplierTransactionDto(
    Guid Id,
    Guid TenantId,
    Guid SupplierId,
    Guid? BranchId,
    string Type,
    decimal Amount,
    string? PaymentMode,
    string? ReferenceNo,
    DateOnly TxnDate,
    string? Notes,
    Guid CreatedBy,
    DateTimeOffset CreatedAt,
    string? DeviceId = null,
    string? OperationId = null,
    Guid? PaymentAccountId = null,
    Guid? ApprovalRequestId = null
);

public record BackupSupplierLedgerEntryDto(
    long Id,
    Guid TenantId,
    Guid SupplierId,
    Guid? BranchId,
    string EntryType,
    decimal Debit,
    decimal Credit,
    DateOnly EntryDate,
    string? RefId,
    DateTimeOffset CreatedAt
);

public record BackupSupplierReturnDto(
    Guid Id,
    Guid TenantId,
    Guid BranchId,
    string ReturnNumber,
    DateOnly ReturnDate,
    Guid SupplierId,
    string? SupplierPhone,
    string? SupplierAddress,
    decimal TotalQty,
    decimal TotalAmount,
    string SettlementType,
    string? Reason,
    string? Notes,
    Guid CreatedBy,
    DateTimeOffset CreatedAt,
    string? DeviceId = null,
    string? OperationId = null
);

public record BackupSupplierReturnItemDto(
    Guid Id,
    Guid TenantId,
    Guid ReturnId,
    Guid? ProductId,
    string ItemName,
    decimal Qty,
    decimal PurchasePrice,
    decimal ReturnRate,
    decimal LineTotal,
    string[]? ImeiNumbers
);

public record BackupExpenseCategoryDto(
    Guid Id,
    Guid TenantId,
    string Name,
    bool IsActive,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt
);

public record BackupExpenseDto(
    Guid Id,
    Guid TenantId,
    Guid? BranchId,
    string Description,
    decimal Amount,
    string Category,
    DateOnly ExpenseDate,
    string? Notes,
    Guid CreatedBy,
    DateTimeOffset CreatedAt,
    string? DeviceId = null,
    string? OperationId = null,
    Guid? CategoryId = null,
    string? PaymentMode = null,
    Guid? PaymentAccountId = null,
    Guid? ApprovalRequestId = null
);

public record BackupLiabilityDto(
    Guid Id,
    Guid TenantId,
    string Title,
    string Type,
    string? LenderName,
    decimal TotalPrincipal,
    DateOnly? DueDate,
    string? Status,
    string? Notes,
    DateTimeOffset CreatedAt
);

public record BackupLiabilityPaymentDto(
    Guid Id,
    Guid TenantId,
    Guid LiabilityId,
    decimal Amount,
    string PaymentMode,
    DateOnly PaymentDate,
    string? Notes,
    DateTimeOffset CreatedAt,
    string? DeviceId = null,
    string? OperationId = null,
    Guid? PaymentAccountId = null
);

public record BackupLocationTypeDto(
    Guid Id,
    Guid TenantId,
    string Code,
    string Name,
    bool MaintainsCashBalance,
    bool HoldsInventory,
    bool IsBuiltIn,
    bool IsActive,
    DateTimeOffset CreatedAt
);

public record BackupApprovalRequestDto(
    Guid Id,
    Guid TenantId,
    Guid? BranchId,
    string OperationType,
    string EntityType,
    string? EntityId,
    Guid RequesterUserId,
    string? RequesterDeviceId,
    DateTimeOffset RequestedAt,
    decimal? RequestedValue,
    decimal? BaselineValue,
    string? RequestReason,
    string? MetadataJson,
    string Decision,
    Guid? ApproverUserId,
    string? ApproverDeviceId,
    DateTimeOffset? DecidedAt,
    string? DecisionComment
);

public record BackupApprovalThresholdDto(
    Guid Id,
    Guid TenantId,
    string OperationType,
    Guid? WorkerUserId,
    decimal ThresholdAmount,
    Guid UpdatedByUserId,
    DateTimeOffset UpdatedAt
);

public record BackupInvoiceSequenceDto(
    Guid TenantId,
    Guid BranchId,
    string SeriesKey,
    int LastSeq
);

public record BackupInventoryTransferDto(
    Guid Id,
    Guid TenantId,
    Guid FromBranchId,
    Guid ToBranchId,
    Guid ProductId,
    decimal Qty,
    string Status,
    Guid[]? ImeiIds,
    Guid CreatedBy,
    DateTimeOffset CreatedAt,
    Guid? ReceivedBy,
    DateTimeOffset? ReceivedAt,
    string? DeviceId = null,
    string? OperationId = null,
    string? ReceivedDeviceId = null,
    string? ReceivedOperationId = null,
    Guid? ProductVariantId = null,
    decimal UnitCost = 0m,
    decimal ReceivedQty = 0,
    decimal DamagedQty = 0,
    decimal ShortQty = 0,
    Guid? DispatchedBy = null,
    DateTimeOffset? DispatchedAt = null,
    Guid? ClosedBy = null,
    DateTimeOffset? ClosedAt = null,
    string? CloseReason = null
);

public record BackupInventoryTransferReceiptDto(
    Guid Id,
    Guid TenantId,
    Guid TransferId,
    Guid BranchId,
    decimal ReceivedQty,
    decimal DamagedQty,
    decimal ShortQty,
    string? Notes,
    Guid ReceivedBy,
    DateTimeOffset ReceivedAt,
    string? DeviceId = null,
    string? OperationId = null
);

public record BackupInventoryTransferDiscrepancyDto(
    Guid Id,
    Guid TenantId,
    Guid TransferId,
    Guid? TransferReceiptId,
    Guid FromBranchId,
    Guid ToBranchId,
    Guid ProductId,
    Guid? ProductVariantId,
    string DiscrepancyType,
    decimal Qty,
    decimal UnitCost,
    string Reason,
    Guid RecordedBy,
    DateTimeOffset RecordedAt,
    string? DeviceId = null,
    string? OperationId = null
);

public record BackupImportBatchDto(
    Guid Id,
    Guid TenantId,
    Guid? BranchId,
    string SourceType,
    string SourceRef,
    string Status,
    string? RecordCounts,
    Guid CreatedBy,
    DateTimeOffset CreatedAt
);

public record BackupDeviceDto(
    Guid Id,
    Guid TenantId,
    string DeviceId,
    string FriendlyName,
    string Platform,
    string Status,
    Guid RequestedByUserId,
    DateTimeOffset EnrolledAt,
    Guid? ApprovedByUserId,
    DateTimeOffset? ApprovedAt,
    Guid? RevokedByUserId,
    DateTimeOffset? RevokedAt,
    string? RevocationReason
);

public record BackupClientDiagnosticReportDto(
    Guid Id,
    Guid TenantId,
    Guid? BranchId,
    Guid? UserId,
    string? DeviceId,
    string? CorrelationId,
    string? OperationId,
    string Severity,
    string Category,
    string Module,
    string? Action,
    string? AppVersion,
    string? ErrorCode,
    string Message,
    string? StackTrace,
    string? SyncState,
    int? RetryCount,
    string? MetadataJson,
    DateTimeOffset OccurredAt,
    DateTimeOffset UploadedAt
);

public record BackupIdempotencyKeyDto(
    Guid TenantId,
    Guid UserId,
    string Key,
    string Endpoint,
    string RequestHash,
    int? ResponseStatus,
    string ResponseBodyJson,
    DateTimeOffset CreatedAt,
    string? OperationId = null,
    string? EffectRef = null
);

public record BackupTenantEncryptionKeyDto(
    Guid Id,
    Guid TenantId,
    int KeyVersion,
    string Algorithm,
    string Status,
    string MasterKeyId,
    string KeyFingerprint,
    string ServerWrappedKey,
    string? RecoveryWrappedKey,
    string? RecoveryKdfSalt,
    string? RecoveryKdfParams,
    Guid CreatedByUserId,
    string? CreatedByDeviceId,
    DateTimeOffset CreatedAt,
    Guid? RotatedByUserId,
    DateTimeOffset? RotatedAt,
    Guid? RevokedByUserId,
    DateTimeOffset? RevokedAt,
    string? RevocationReason
);

public record BackupStockCountSessionDto(
    Guid Id,
    Guid TenantId,
    Guid BranchId,
    string CountNumber,
    string Status,
    string? Notes,
    DateTimeOffset CreatedAt,
    Guid CreatedBy,
    DateTimeOffset? ReconciledAt,
    Guid? ReconciledBy,
    DateTimeOffset? CancelledAt,
    Guid? CancelledBy,
    string? CancelReason,
    string? DeviceId = null,
    string? OperationId = null
);

public record BackupStockCountLineDto(
    Guid Id,
    Guid TenantId,
    Guid SessionId,
    Guid ProductId,
    Guid? ProductVariantId,
    decimal SystemQty,
    decimal CountedQty,
    decimal UnitCost,
    string? Notes
);

public record BackupPendingStockDiscrepancyDto(
    Guid Id,
    Guid TenantId,
    Guid BranchId,
    Guid SaleId,
    Guid SaleItemId,
    string InvoiceNumber,
    Guid ProductId,
    Guid? ProductVariantId,
    decimal RequestedQty,
    decimal AvailableQtyBeforeSale,
    decimal ShortageQty,
    decimal UnitCost,
    string Status,
    bool IsOfflineSync,
    Guid CreatedBy,
    DateTimeOffset CreatedAt,
    string? DeviceId = null,
    string? OperationId = null,
    Guid? ResolvedBy = null,
    DateTimeOffset? ResolvedAt = null,
    string? ResolutionType = null,
    string? ResolutionNotes = null,
    decimal? AdjustmentQty = null,
    string? AdjustmentReferenceId = null
);

public record BackupProductVariantDto(
    Guid Id,
    Guid TenantId,
    Guid ProductId,
    string Sku,
    string Name,
    decimal SellPrice,
    decimal PurchasePrice,
    Dictionary<string, string>? AttributeValues,
    bool IsDefault,
    bool IsActive,
    DateTimeOffset CreatedAt,
    decimal? WholesalePrice = null,
    decimal? MinimumSellingPrice = null,
    decimal? SavingsSpecialPrice = null,
    string? UnitOfMeasure = null,
    bool? AllowDecimalQty = null,
    string? SecondaryUnitOfMeasure = null,
    decimal? SecondaryToBaseFactor = null,
    decimal? Mrp = null,
    decimal? ExchangePrice = null
);

public record BackupDocumentAttachmentDto(
    Guid Id,
    Guid TenantId,
    Guid? BranchId,
    string OwnerType,
    Guid OwnerId,
    string DocumentKind,
    string OriginalFileName,
    string ContentType,
    long SizeBytes,
    string PlaintextSha256,
    string StorageBucket,
    string StorageKey,
    string StorageSha256,
    bool IsEncrypted,
    int? EncryptionKeyVersion,
    string? EncryptionEnvelopeVersion,
    Guid UploadedByUserId,
    string? UploadedByDeviceId,
    string? OperationId,
    DateTimeOffset UploadedAt,
    string Status,
    Guid? RemovedByUserId = null,
    string? RemovedByDeviceId = null,
    DateTimeOffset? RemovedAt = null,
    string? RemovalReason = null,
    Guid? ReplacedByAttachmentId = null
);

public record BackupWasooliAssignmentDto(
    Guid Id,
    Guid TenantId,
    Guid WorkerUserId,
    Guid CustomerId,
    Guid? BranchId,
    decimal? TargetAmount,
    DateOnly? DueDate,
    string? Notes,
    string Status,
    Guid AssignedByUserId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? CompletedAt = null,
    DateTimeOffset? CancelledAt = null,
    Guid? CancelledByUserId = null,
    string? CancelReason = null
);

public record BackupWasooliCollectionDto(
    Guid Id,
    Guid TenantId,
    Guid CustomerAccountPaymentId,
    Guid? AssignmentId,
    Guid CustomerId,
    Guid BranchId,
    Guid WorkerUserId,
    Guid EnteredByUserId,
    string Source,
    decimal Amount,
    string PaymentMode,
    DateOnly CollectionDate,
    DateTimeOffset CreatedAt,
    string? Reference = null,
    string? Notes = null,
    string? DeviceId = null,
    string? OperationId = null,
    string? IdempotencyKey = null
);

public record BackupWasooliDepositDto(
    Guid Id,
    Guid TenantId,
    Guid WorkerUserId,
    Guid BranchId,
    decimal DeclaredDepositAmount,
    decimal? VerifiedAmount,
    decimal? DiscrepancyAmount,
    string Source,
    string Status,
    DateOnly DepositDate,
    Guid SubmittedByUserId,
    DateTimeOffset SubmittedAt,
    Guid? VerifiedByUserId = null,
    DateTimeOffset? VerifiedAt = null,
    string? Notes = null,
    string? VerificationNotes = null,
    string? DeviceId = null,
    string? OperationId = null,
    string? IdempotencyKey = null
);

public record BackupWorkerCashLedgerEntryDto(
    long Id,
    Guid TenantId,
    Guid WorkerUserId,
    Guid BranchId,
    string EntryType,
    decimal Debit,
    decimal Credit,
    DateOnly EntryDate,
    Guid? CollectionId,
    Guid? DepositId,
    string RefId,
    Guid RecordedByUserId,
    DateTimeOffset CreatedAt,
    string? DeviceId = null,
    string? OperationId = null
);

public record BackupEmployeeAdvanceDto(
    Guid Id,
    Guid TenantId,
    Guid EmployeeUserId,
    Guid? BranchId,
    string AdvanceType,
    decimal PrincipalAmount,
    DateOnly AdvanceDate,
    string Status,
    string? Notes,
    Guid CreatedByUserId,
    string? CreatedByDeviceId,
    DateTimeOffset CreatedAt,
    Guid ApprovedByUserId,
    string? ApprovedByDeviceId,
    DateTimeOffset ApprovedAt,
    DateTimeOffset UpdatedAt,
    Guid? DisbursedByUserId = null,
    string? DisbursedByDeviceId = null,
    DateTimeOffset? DisbursedAt = null,
    DateOnly? DisbursementDate = null,
    string? DisbursementPaymentMode = null,
    Guid? DisbursementPaymentAccountId = null,
    string? DisbursementReference = null,
    DateTimeOffset? SettledAt = null,
    Guid? CancelledByUserId = null,
    string? CancelledByDeviceId = null,
    DateTimeOffset? CancelledAt = null,
    string? CancelReason = null
);

public record BackupEmployeeAdvanceLedgerEntryDto(
    Guid Id,
    Guid TenantId,
    Guid AdvanceId,
    Guid EmployeeUserId,
    Guid? BranchId,
    string EntryType,
    decimal Debit,
    decimal Credit,
    DateOnly EntryDate,
    Guid RecordedByUserId,
    DateTimeOffset CreatedAt,
    string? PaymentMode = null,
    Guid? PaymentAccountId = null,
    Guid? LinkedExpenseId = null,
    Guid? ReversedEntryId = null,
    string? Reference = null,
    string? Notes = null,
    string? DeviceId = null,
    string? OperationId = null
);

public record BackupCustomerSavingsAccountDto(
    Guid Id,
    Guid TenantId,
    Guid CustomerId,
    string Status,
    DateTimeOffset EnrolledAt,
    DateTimeOffset? ClosedAt,
    Guid CreatedByUserId,
    string? CreatedByDeviceId,
    DateTimeOffset UpdatedAt
);

public record BackupCustomerSavingsLedgerEntryDto(
    Guid Id,
    Guid TenantId,
    Guid SavingsAccountId,
    Guid CustomerId,
    Guid? BranchId,
    string EntryType,
    decimal Debit,
    decimal Credit,
    DateOnly EntryDate,
    Guid RecordedByUserId,
    DateTimeOffset CreatedAt,
    string? PaymentMode = null,
    Guid? PaymentAccountId = null,
    string? Reference = null,
    string? Notes = null,
    Guid? SaleId = null,
    Guid? CounterpartyCustomerId = null,
    Guid? TransferGroupId = null,
    Guid? ReversedEntryId = null,
    Guid? ApprovalRequestId = null,
    Guid? ApprovedByUserId = null,
    string? ApprovedByDeviceId = null,
    DateTimeOffset? ApprovedAt = null,
    string? DeviceId = null,
    string? OperationId = null
);

public record BackupCustomerSavingsGiftDto(
    Guid Id,
    Guid TenantId,
    Guid SavingsAccountId,
    Guid CustomerId,
    Guid BranchId,
    string GiftType,
    Guid? SaleId,
    string? OccasionName,
    Guid? ProductId,
    Guid? ProductVariantId,
    string ItemDescription,
    decimal Quantity,
    decimal EstimatedValue,
    bool StockDeducted,
    string? Notes,
    DateOnly GivenDate,
    Guid RecordedByUserId,
    string? DeviceId,
    string? OperationId,
    DateTimeOffset CreatedAt
);

public record BackupFinancialAccountDto(
    Guid Id,
    Guid TenantId,
    string Code,
    string Name,
    string AccountType,
    Guid? BranchId,
    Guid? OwnerUserId,
    string? BankName,
    string? AccountNumberLast4,
    string? UpiVpa,
    bool IsSystem,
    bool IsActive,
    Guid CreatedByUserId,
    string? DeviceId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt
);

public record BackupInternalTransferDto(
    Guid Id,
    Guid TenantId,
    string TransferNumber,
    Guid FromAccountId,
    Guid? FromBranchId,
    Guid ToAccountId,
    Guid? ToBranchId,
    decimal Amount,
    DateOnly TransferDate,
    string? Reference,
    string? Notes,
    Guid? ReversalOfTransferId,
    string? ReversalReason,
    Guid RecordedByUserId,
    string? DeviceId,
    string? OperationId,
    string? IdempotencyKey,
    DateTimeOffset CreatedAt
);

public record BackupFinancialAccountLedgerEntryDto(
    long Id,
    Guid TenantId,
    Guid AccountId,
    Guid? BranchId,
    string EntryType,
    decimal Debit,
    decimal Credit,
    DateOnly EntryDate,
    Guid? TransferId,
    string RefType,
    string RefId,
    string? Notes,
    Guid RecordedByUserId,
    string? DeviceId,
    string? OperationId,
    DateTimeOffset CreatedAt
);

public record BackupDailyCashSessionDto(
    Guid Id,
    Guid TenantId,
    Guid BranchId,
    DateOnly BusinessDate,
    string Status,
    decimal OpeningCash,
    string? OpeningNotes,
    Guid OpenedByUserId,
    string? OpenedByDeviceId,
    DateTimeOffset OpenedAt,
    decimal? ExpectedClosingCash,
    decimal? CountedClosingCash,
    decimal? DiscrepancyAmount,
    string? DiscrepancyReason,
    Guid? SubmittedByUserId,
    string? SubmittedByDeviceId,
    DateTimeOffset? SubmittedAt,
    Guid? ApprovedByUserId,
    string? ApprovedByDeviceId,
    DateTimeOffset? ApprovedAt,
    string? ApprovalNotes,
    DateTimeOffset? ClosedAt,
    int ReopenCount,
    Guid? LastReopenedByUserId,
    string? LastReopenedByDeviceId,
    DateTimeOffset? LastReopenedAt,
    string? LastReopenReason
);

public record BackupDailyCashSessionEventDto(
    long Id,
    Guid TenantId,
    Guid SessionId,
    Guid BranchId,
    DateOnly BusinessDate,
    string EventType,
    decimal? OpeningCash,
    decimal? ExpectedClosingCash,
    decimal? CountedClosingCash,
    decimal? DiscrepancyAmount,
    string? Reason,
    Guid ActorUserId,
    string? DeviceId,
    string? OperationId,
    DateTimeOffset CreatedAt
);

public record BackupOpeningBalanceSessionDto(
    Guid Id,
    Guid TenantId,
    DateOnly AsOfDate,
    string Status,
    string ControlTotalsJson,
    Guid? SignedOffByUserId,
    string? SignedOffByDeviceId,
    DateTimeOffset? SignedOffAt,
    string? SignOffNotes,
    Guid CreatedByUserId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt
);

public record BackupOpeningBalanceBatchDto(
    Guid Id,
    Guid TenantId,
    Guid SessionId,
    string BatchNumber,
    string Category,
    string SourceFormat,
    string? FileName,
    string Status,
    DateOnly AsOfDate,
    string PayloadHash,
    int TotalRows,
    int ValidRows,
    int InvalidRows,
    int DuplicateRows,
    decimal TotalAmount,
    Guid SubmittedByUserId,
    string? SubmittedByDeviceId,
    string? OperationId,
    Guid? PostedByUserId,
    string? PostedByDeviceId,
    DateTimeOffset? PostedAt,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt
);

public record BackupOpeningBalanceStagedLineDto(
    Guid Id,
    Guid TenantId,
    Guid BatchId,
    int LineNumber,
    string? ExternalRef,
    string? EntityKey,
    decimal Amount,
    decimal? Quantity,
    decimal? UnitCost,
    string NormalizedDataJson,
    bool IsValid,
    bool IsDuplicate,
    string ValidationErrorsJson,
    string? PostedRefType,
    string? PostedRefId,
    DateTimeOffset CreatedAt
);

public record BackupOpeningBalanceJournalEntryDto(
    long Id,
    Guid TenantId,
    Guid SessionId,
    Guid BatchId,
    string Category,
    string AccountCode,
    string AccountName,
    string AccountSide,
    decimal Debit,
    decimal Credit,
    DateOnly EntryDate,
    string SubLedgerType,
    string SubLedgerRefId,
    Guid? EntityId,
    Guid? BranchId,
    string? Notes,
    Guid RecordedByUserId,
    string? DeviceId,
    string? OperationId,
    DateTimeOffset CreatedAt
);

public record BackupInventoryCostPoolDto(
    Guid Id,
    Guid TenantId,
    Guid ProductId,
    Guid? ProductVariantId,
    decimal TotalQty,
    decimal AverageUnitCost,
    decimal LastRecognizedUnitCost,
    DateTimeOffset UpdatedAt
);

public record BackupInventoryCostHistoryDto(
    Guid Id,
    Guid TenantId,
    Guid BranchId,
    Guid ProductId,
    Guid? ProductVariantId,
    Guid? PurchaseId,
    decimal PreviousAvgCost,
    decimal NewAvgCost,
    decimal PreviousTotalQty,
    decimal AddedQty,
    decimal NewTotalQty,
    decimal BasePurchaseRate,
    decimal Freight,
    decimal PurchaseDiscount,
    decimal NonCreditableTax,
    decimal OtherAdjustments,
    decimal TotalLandedCost,
    decimal RecognizedUnitCost,
    DateTimeOffset CreatedAt,
    Guid CreatedBy,
    string? DeviceId,
    string? OperationId
);

public record BackupCreditNoteDto(
    Guid Id,
    Guid TenantId,
    Guid BranchId,
    string CreditNoteNumber,
    DateOnly CreditNoteDate,
    Guid? OriginalSaleId,
    string? OriginalInvoiceNumber,
    Guid? SaleExchangeId,
    Guid? CustomerId,
    string CustomerName,
    string? CustomerGstin,
    string? PlaceOfSupplyStateCode,
    bool IsInterState,
    bool IsNoBillReturn,
    Guid? NoBillApprovalRequestId,
    string? EvidenceNotes,
    string Reason,
    decimal TotalTaxable,
    decimal TotalCgst,
    decimal TotalSgst,
    decimal TotalIgst,
    decimal GrandTotal,
    Guid CreatedBy,
    DateTimeOffset CreatedAt,
    string? DeviceId = null,
    string? OperationId = null
);

public record BackupCreditNoteItemDto(
    Guid Id,
    Guid TenantId,
    Guid CreditNoteId,
    Guid? OriginalSaleItemId,
    Guid? ProductId,
    Guid? ProductVariantId,
    string ItemName,
    string Category,
    string? HsnSnapshot,
    decimal GstRate,
    decimal Qty,
    decimal UnitPrice,
    decimal Taxable,
    decimal Cgst,
    decimal Sgst,
    decimal Igst,
    decimal LineTotal,
    bool IsDamaged,
    string? Imei = null
);

public record BackupDebitNoteDto(
    Guid Id,
    Guid TenantId,
    Guid BranchId,
    string DebitNoteNumber,
    DateOnly DebitNoteDate,
    Guid SupplierReturnId,
    Guid? PurchaseId,
    string? SupplierInvoiceNumber,
    Guid SupplierId,
    string SupplierName,
    string? SupplierGstin,
    string? SupplierPhone,
    string? SupplierAddress,
    string? PlaceOfSupplyStateCode,
    bool IsInterState,
    string SettlementType,
    string? Reason,
    string? Notes,
    decimal TotalQty,
    decimal TotalTaxable,
    decimal TotalCgst,
    decimal TotalSgst,
    decimal TotalIgst,
    decimal GrandTotal,
    Guid CreatedBy,
    DateTimeOffset CreatedAt,
    string? DeviceId = null,
    string? OperationId = null
);

public record BackupDebitNoteItemDto(
    Guid Id,
    Guid TenantId,
    Guid DebitNoteId,
    Guid SupplierReturnItemId,
    Guid? ProductId,
    string ItemName,
    string? HsnSnapshot,
    decimal GstRate,
    decimal Qty,
    decimal ReturnRate,
    decimal Taxable,
    decimal Cgst,
    decimal Sgst,
    decimal Igst,
    decimal LineTotal,
    string[]? ImeiNumbers = null
);

public record BackupDeliveryChallanDto(
    Guid Id,
    Guid TenantId,
    Guid BranchId,
    string ChallanNumber,
    DateOnly ChallanDate,
    string ChallanType,
    Guid? CustomerId,
    string RecipientName,
    string? RecipientGstin,
    string? RecipientAddress,
    string? PlaceOfSupplyStateCode,
    string? VehicleNumber,
    string? TransporterName,
    string? Notes,
    decimal TotalQty,
    decimal DeclaredValue,
    string Status,
    Guid? ConvertedSaleId,
    Guid CreatedBy,
    DateTimeOffset CreatedAt,
    string? DeviceId = null,
    string? OperationId = null
);

public record BackupDeliveryChallanItemDto(
    Guid Id,
    Guid TenantId,
    Guid DeliveryChallanId,
    Guid? ProductId,
    Guid? ProductVariantId,
    string ItemName,
    string? HsnSnapshot,
    decimal Qty,
    decimal UnitValue,
    decimal LineTotal,
    string? Imei = null
);

public record BackupPaymentReceiptDto(
    Guid Id,
    Guid TenantId,
    Guid BranchId,
    string ReceiptNumber,
    DateOnly ReceiptDate,
    Guid? CustomerPaymentId,
    Guid? CustomerAccountPaymentId,
    Guid? SaleId,
    string? InvoiceNumber,
    Guid? CustomerId,
    string CustomerName,
    string PaymentMode,
    decimal Amount,
    string? Notes,
    Guid CreatedBy,
    DateTimeOffset CreatedAt,
    string? DeviceId = null,
    string? OperationId = null
);

public record BackupInvoiceNumberRangeDto(
    Guid Id,
    Guid TenantId,
    Guid BranchId,
    string DeviceId,
    string SeriesKey,
    string BranchCode,
    string FinancialYearLabel,
    int RangeStart,
    int RangeEnd,
    int NextSeq,
    string Status,
    Guid AllocatedByUserId,
    DateTimeOffset AllocatedAt,
    DateTimeOffset UpdatedAt
);

public record BackupPaymentVerificationDto(
    Guid Id,
    Guid TenantId,
    Guid BranchId,
    Guid CustomerPaymentId,
    Guid SaleId,
    string PaymentMode,
    decimal Amount,
    Guid ClearingAccountId,
    Guid? SettlementAccountId,
    string? PaymentReference,
    string? MaskedPayerDetails,
    string Status,
    string? DeviceId,
    string? OperationId,
    Guid RecordedByUserId,
    DateTimeOffset RecordedAt,
    string? VerificationEvidence,
    decimal? VerifiedAmount,
    string? MismatchReason,
    Guid? VerifiedByUserId,
    DateTimeOffset? VerifiedAt,
    Guid? SettlementTransferId,
    Guid? ExceptionApprovalRequestId
);

public record BackupProductCategoryDto(
    Guid Id,
    Guid TenantId,
    string Name,
    string? Description,
    bool IsActive,
    DateTimeOffset CreatedAt
);

public record BackupCategoryAttributeDto(
    Guid Id,
    Guid TenantId,
    Guid CategoryId,
    string Key,
    string Name,
    string DataType,
    bool IsRequired,
    string? Unit,
    string[] AllowedValues,
    int SortOrder,
    DateTimeOffset CreatedAt
);

public record BackupProductBarcodeDto(
    Guid Id,
    Guid TenantId,
    Guid ProductId,
    Guid ProductVariantId,
    string Barcode,
    string NormalizedBarcode,
    string BarcodeType,
    string Format,
    bool IsPrimary,
    DateTimeOffset CreatedAt,
    Guid? CreatedByUserId = null
);

public record BackupSaleExchangeDto(
    Guid Id,
    Guid TenantId,
    Guid BranchId,
    Guid OriginalSaleId,
    Guid ReplacementSaleId,
    Guid ReturnBranchId,
    decimal ReturnAmount,
    decimal ReplacementAmount,
    decimal NetDifference,
    string Direction,
    decimal SettlementAmount,
    string? SettlementPaymentMode,
    string Reason,
    Guid CreatedBy,
    DateTimeOffset CreatedAt,
    string? DeviceId = null,
    string? OperationId = null
);

public record BackupSaleExchangeItemDto(
    Guid Id,
    Guid TenantId,
    Guid SaleExchangeId,
    Guid OriginalSaleItemId,
    Guid? ProductId,
    decimal Qty,
    decimal ReturnAmount,
    bool IsDamaged
);
