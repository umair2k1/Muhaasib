package com.muhaasib.app.data.local

import androidx.room.Entity
import androidx.room.Index
import androidx.room.PrimaryKey
import java.math.BigDecimal

@Entity(tableName = "branches")
data class BranchEntity(
    @PrimaryKey val id: String,
    val code: String,
    val name: String,
    val address: String?,
    val phone: String?,
    val locationType: String,
    val maintainsCashBalance: Boolean,
    val holdsInventory: Boolean,
    val isActive: Boolean,
    val lastSyncedAtEpochMs: Long,
)

@Entity(
    tableName = "cached_products",
    indices = [Index(value = ["category"]), Index(value = ["name"])],
)
data class ProductCacheEntity(
    @PrimaryKey val id: String,
    val name: String,
    val category: String,
    val sellPrice: BigDecimal,
    val purchasePrice: BigDecimal,
    val gstRate: BigDecimal,
    val isTaxable: Boolean,
    val hsnCode: String?,
    val description: String?,
    val isActive: Boolean,
    val lastSyncedAtEpochMs: Long,
    val unitOfMeasure: String = "pcs",
    val allowDecimalQty: Boolean = false,
    val secondaryUnitOfMeasure: String? = null,
    val secondaryToBaseFactor: BigDecimal? = null,
    val mrp: BigDecimal? = null,
    val exchangePrice: BigDecimal? = null,
)

@Entity(
    tableName = "cached_inventory",
    primaryKeys = ["productId", "branchId"],
    indices = [Index(value = ["branchId", "category"]), Index(value = ["branchId", "productName"])],
)
data class InventoryCacheEntity(
    val productId: String,
    val branchId: String,
    val productName: String,
    val category: String,
    val stockQty: BigDecimal,
    val costPrice: BigDecimal,
    val effectiveSellPrice: BigDecimal,
    val gstRate: BigDecimal,
    val hsnCode: String?,
    val stockStatus: String,
    val lastSyncedAtEpochMs: Long,
    val unitOfMeasure: String = "pcs",
    val allowDecimalQty: Boolean = false,
    val secondaryUnitOfMeasure: String? = null,
    val secondaryToBaseFactor: BigDecimal? = null,
    val mrp: BigDecimal? = null,
    val exchangePrice: BigDecimal? = null,
)

@Entity(
    tableName = "cached_customers",
    indices = [Index(value = ["name"]), Index(value = ["phone"])],
)
data class CustomerCacheEntity(
    @PrimaryKey val id: String,
    val name: String,
    val phone: String?,
    val totalPurchases: BigDecimal,
    val currentCreditBalance: BigDecimal,
    val lastSyncedAtEpochMs: Long,
)

@Entity(
    tableName = "cached_sales",
    indices = [Index(value = ["branchId", "saleDateIso"])],
)
data class SaleCacheEntity(
    @PrimaryKey val id: String,
    val branchId: String,
    val invoiceNumber: String,
    val saleDateIso: String,
    val customerName: String,
    val grandTotal: BigDecimal,
    val amountPaid: BigDecimal,
    val balance: BigDecimal,
    val hasDue: Boolean,
    val status: String,
    val invoiceType: String,
    val paymentMode: String?,
    val lastSyncedAtEpochMs: Long,
)

@Entity(tableName = "sync_metadata")
data class SyncMetadataEntity(
    @PrimaryKey val scopeKey: String,
    val lastSyncedAtEpochMs: Long,
    val recordCount: Int,
    val status: String,
    val lastError: String? = null,
)

object OutboxStatuses {
    const val DRAFT = "DRAFT"
    const val PENDING_SYNC = "PENDING_SYNC"
    const val SYNCING = "SYNCING"
    const val SYNCED = "SYNCED"
    const val NEEDS_ATTENTION = "NEEDS_ATTENTION"
    const val FAILED = "FAILED"
}

object OutboxOperationTypes {
    const val SALE_CHECKOUT = "SaleCheckout"
    const val CUSTOMER_CREATE = "CustomerCreate"
    const val SALE_PAYMENT = "SalePayment"
    const val PURCHASE_CREATE = "PurchaseCreate"
    const val EXPENSE_CREATE = "ExpenseCreate"
    const val WASOOLI_COLLECTION = "WasooliCollection"
    const val SALE_RETURN = "SaleReturn"
    const val SALE_EXCHANGE = "SaleExchange"
    const val SUPPLIER_PAYMENT = "SupplierPayment"
    const val TRANSFER_DISPATCH = "TransferDispatch"
    const val TRANSFER_RECEIPT = "TransferReceipt"
}

object PaymentVerificationStatuses {
    const val PENDING_VERIFICATION = "PENDING_VERIFICATION"
    const val VERIFIED = "VERIFIED"
    const val MISMATCH = "MISMATCH"
    const val REVERSED = "REVERSED"
    const val NOT_REQUIRED = "NOT_REQUIRED"
}

@Entity(
    tableName = "outbox_operations",
    indices = [
        Index(value = ["status"], name = "index_outbox_operations_status"),
        Index(value = ["createdAtEpochMs"], name = "index_outbox_operations_createdAtEpochMs"),
        Index(value = ["branchId", "status"], name = "index_outbox_operations_branchId_status"),
    ],
)
data class OutboxOperationEntity(
    @PrimaryKey val operationId: String,
    val operationType: String,
    val status: String,
    val branchId: String?,
    val customerId: String?,
    val userId: String?,
    val deviceId: String?,
    val title: String,
    val summary: String?,
    val amount: BigDecimal?,
    val paymentMode: String?,
    val paymentVerificationStatus: String?,
    val payloadJson: String,
    val dependencyOperationId: String?,
    val createdAtEpochMs: Long,
    val updatedAtEpochMs: Long,
    val lastAttemptAtEpochMs: Long?,
    val nextAttemptAtEpochMs: Long?,
    val retryCount: Int,
    val lastErrorCode: String?,
    val lastErrorMessage: String?,
    val conflictReasonCode: String?,
    val needsOwnerReview: Boolean,
    val approvalRequestId: String?,
    val approvalRequestedAtEpochMs: Long?,
    val approvalStatus: String?,
    val serverEntityId: String?,
    val serverReference: String?,
    val syncedAtEpochMs: Long?,
    val offlineSinceEpochMs: Long,
)

@Entity(
    tableName = "provisional_inventory_movements",
    primaryKeys = ["operationId", "productId"],
    indices = [Index(value = ["branchId", "productId"], name = "index_provisional_inventory_movements_branchId_productId")],
)
data class ProvisionalInventoryMovementEntity(
    val operationId: String,
    val branchId: String,
    val productId: String,
    val productName: String,
    val qtyDelta: BigDecimal,
    val createdAtEpochMs: Long,
)

@Entity(tableName = "cached_offline_queue_limits")
data class QueueLimitCacheEntity(
    @PrimaryKey val scopeKey: String,
    val effectiveScope: String?,
    val maxPendingValue: BigDecimal?,
    val maxPendingCount: Int?,
    val maxOfflineDurationMinutes: Int?,
    val warningPercent: Int?,
    val syncedAtEpochMs: Long,
)

@Entity(
    tableName = "cached_barcodes",
    indices = [
        Index(value = ["normalizedBarcode"]),
        Index(value = ["productVariantId"]),
    ],
)
data class BarcodeCacheEntity(
    @PrimaryKey val id: String,
    val productId: String,
    val productVariantId: String,
    val barcode: String,
    val normalizedBarcode: String,
    val barcodeType: String,
    val format: String,
    val isPrimary: Boolean,
    val lastSyncedAtEpochMs: Long,
    val productName: String? = null,
    val variantName: String? = null,
    val sku: String? = null,
    val category: String? = null,
    val sellPrice: BigDecimal? = null,
    val gstRate: BigDecimal? = null,
    val hsnCode: String? = null,
    val syncedBranchId: String? = null,
    val unitOfMeasure: String = "pcs",
    val allowDecimalQty: Boolean = false,
    val secondaryUnitOfMeasure: String? = null,
    val secondaryToBaseFactor: BigDecimal? = null,
    val mrp: BigDecimal? = null,
    val exchangePrice: BigDecimal? = null,
)

@Entity(
    tableName = "cached_invoice_ranges",
    indices = [
        Index(value = ["branchId", "deviceId", "seriesKey", "status"], name = "index_cached_invoice_ranges_lookup"),
    ],
)
data class CachedInvoiceRangeEntity(
    @PrimaryKey val id: String,
    val branchId: String,
    val deviceId: String,
    val seriesKey: String,
    val branchCode: String,
    val financialYearLabel: String,
    val rangeStart: Int,
    val rangeEnd: Int,
    val nextSeq: Int,
    val status: String,
    val allocatedAtEpochMs: Long,
    val syncedAtEpochMs: Long,
)

