package com.muhaasib.app.data.offline

import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.data.local.QueueLimitCacheEntity
import kotlinx.serialization.Contextual
import kotlinx.serialization.Serializable
import java.math.BigDecimal

@Serializable
data class OfflineCheckoutLinePayload(
    val productId: String,
    val productName: String,
    @Contextual val qty: BigDecimal,
    val imei: String? = null,
    val isGift: Boolean = false,
    @Contextual val overridePricePerUnit: BigDecimal? = null,
    val productVariantId: String? = null,
    val unit: String? = null,
    val unitOfMeasure: String = "pcs",
    @Contextual val enteredQty: BigDecimal? = null,
    val enteredUnit: String? = null,
    @Contextual val unitPrice: BigDecimal? = null,
    val priceTier: String? = null,
    @Contextual val discountPercent: BigDecimal? = null,
    @Contextual val discountAmount: BigDecimal? = null,
    val hsnCode: String? = null,
    @Contextual val gstRate: BigDecimal? = null,
    @Contextual val lineDiscountAmount: BigDecimal? = null,
)

@Serializable
data class OfflineCheckoutPayload(
    val localSaleId: String,
    val localInvoiceNumber: String,
    val branchId: String,
    val lines: List<OfflineCheckoutLinePayload>,
    val customerId: String? = null,
    val walkInCustomerName: String? = null,
    @Contextual val invoiceDiscount: BigDecimal = BigDecimal.ZERO,
    @Contextual val invoiceDiscountPercent: BigDecimal? = null,
    val invoiceType: String = "TaxInvoice",
    val payments: List<OfflinePaymentLinePayload>,
    val description: String? = null,
    @Contextual val estimatedGrandTotal: BigDecimal = BigDecimal.ZERO,
    @Contextual val totalPaid: BigDecimal = BigDecimal.ZERO,
    val dueDate: String? = null,
    val reservedInvoiceNumber: String? = null,
    val isProvisionalNumber: Boolean = false,
    val shopGstin: String? = null,
    @Contextual val totalTaxAmount: BigDecimal? = null,
    @Contextual val cgstAmount: BigDecimal? = null,
    @Contextual val sgstAmount: BigDecimal? = null,
    @Contextual val igstAmount: BigDecimal? = null,
)

@Serializable
data class OfflinePaymentLinePayload(
    val paymentMode: String,
    @Contextual val amount: BigDecimal,
    val paymentReference: String? = null,
    val maskedPayerDetails: String? = null,
)

@Serializable
data class OfflineCustomerCreatePayload(
    val localCustomerId: String,
    val name: String,
    val phone: String? = null,
    val gstin: String? = null,
)

@Serializable
data class OfflineSalePaymentPayload(
    val saleId: String,
    val branchId: String,
    @Contextual val amount: BigDecimal,
    val paymentMode: String,
    val localPaymentReference: String,
    val paymentReferenceDetail: String? = null,
    val maskedPayerDetails: String? = null,
)

@Serializable
data class OfflinePurchaseCreatePayload(
    val branchId: String,
    val productId: String,
    @Contextual val qty: BigDecimal,
    @Contextual val purchaseRate: BigDecimal,
    val supplierId: String? = null,
    val supplierName: String? = null,
    val supplierPhone: String? = null,
    val supplierAddress: String? = null,
    val purchaseDate: String? = null,
    val supplierInvoiceNo: String? = null,
    val imeis: List<String>? = null,
    val productVariantId: String? = null,
    @Contextual val freight: BigDecimal? = null,
    @Contextual val purchaseDiscount: BigDecimal? = null,
    @Contextual val nonCreditableTax: BigDecimal? = null,
    @Contextual val otherAdjustments: BigDecimal? = null,
    @Contextual val amountPaid: BigDecimal? = null,
    val paymentMode: String? = null,
    val paymentAccountId: String? = null,
    val documentClassification: String? = null,
)

@Serializable
data class OfflineExpenseCreatePayload(
    val branchId: String,
    val description: String,
    @Contextual val amount: BigDecimal,
    val category: String,
    val expenseDate: String? = null,
    val notes: String? = null,
    val paymentMode: String? = null,
    val paymentAccountId: String? = null,
    val categoryId: String? = null,
    val approvalRequestId: String? = null,
)

@Serializable
data class OfflineWasooliCollectionPayload(
    val branchId: String,
    val customerId: String,
    @Contextual val amount: BigDecimal,
    val paymentMode: String,
    val assignmentId: String? = null,
    val reference: String? = null,
    val notes: String? = null,
)

@Serializable
data class OfflineSaleReturnPayload(
    val saleId: String,
    val branchId: String,
    val saleItemIds: List<String>? = null,
    val reason: String,
    @Contextual val refundAmount: BigDecimal,
    val returnBranchId: String? = null,
    val damagedSaleItemIds: List<String>? = null,
)

@Serializable
data class OfflineSaleExchangePayload(
    val saleId: String,
    val branchId: String,
    val returnSaleItemIds: List<String>,
    val replacementLines: List<OfflineCheckoutLinePayload>,
    val reason: String,
    @Contextual val returnAmount: BigDecimal? = null,
    val damagedSaleItemIds: List<String>? = null,
    val returnBranchId: String? = null,
    @Contextual val replacementInvoiceDiscount: BigDecimal = BigDecimal.ZERO,
    val settlementPayments: List<OfflinePaymentLinePayload> = emptyList(),
    @Contextual val refundSettlementAmount: BigDecimal? = null,
    val refundSettlementPaymentMode: String? = null,
    val description: String? = null,
)

@Serializable
data class OfflineSupplierPaymentPayload(
    val supplierId: String,
    val branchId: String,
    val type: String = "Payment",
    @Contextual val amount: BigDecimal,
    val paymentMode: String? = null,
    val referenceNo: String? = null,
    val txnDate: String,
    val notes: String? = null,
    val paymentAccountId: String? = null,
    val approvalRequestId: String? = null,
)

@Serializable
data class OfflineTransferDispatchPayload(
    val transferId: String,
    val branchId: String,
)

@Serializable
data class OfflineTransferReceiptPayload(
    val transferId: String,
    val branchId: String,
    @Contextual val receivedQty: BigDecimal? = null,
    @Contextual val damagedQty: BigDecimal = BigDecimal.ZERO,
    @Contextual val shortQty: BigDecimal = BigDecimal.ZERO,
    val closeRemainderAsShortage: Boolean = false,
    val discrepancyReason: String? = null,
    val notes: String? = null,
    val receivedImeiStrings: List<String>? = null,
    val damagedImeiStrings: List<String>? = null,
    val shortImeiStrings: List<String>? = null,
)

enum class GlobalSyncBadgeState {
    ONLINE,
    OFFLINE,
    SYNCING,
    PENDING_SYNC,
    NEEDS_ATTENTION,
    ALL_SYNCED,
}

data class GlobalSyncStatus(
    val isOnline: Boolean = false,
    val badgeState: GlobalSyncBadgeState = GlobalSyncBadgeState.ONLINE,
    val syncingCount: Int = 0,
    val pendingCount: Int = 0,
    val needsAttentionCount: Int = 0,
    val failedCount: Int = 0,
    val pendingVerificationCount: Int = 0,
    val pendingValue: BigDecimal = BigDecimal.ZERO,
    val oldestPendingSinceEpochMs: Long? = null,
    val warningMessage: String? = null,
    val hardLimitBreached: Boolean = false,
)

data class QueuePolicyEvaluation(
    val allowNormalEnqueue: Boolean,
    val warning: Boolean,
    val hardLimitBreached: Boolean,
    val breachedDimensions: List<String>,
    val reason: String?,
    val warningMessage: String?,
    val effectiveLimits: QueueLimitCacheEntity?,
)

sealed interface OfflineEnqueueOutcome {
    data class Enqueued(
        val operationId: String,
        val localEntityId: String,
        val localReference: String,
        val triggeredImmediateSync: Boolean,
        val warningMessage: String? = null,
    ) : OfflineEnqueueOutcome

    data class HardLimitBlocked(
        val reason: String,
        val breachedDimensions: List<String>,
        val pendingValue: BigDecimal,
        val pendingCount: Int,
    ) : OfflineEnqueueOutcome

    data class Error(val error: ApiError) : OfflineEnqueueOutcome
}
