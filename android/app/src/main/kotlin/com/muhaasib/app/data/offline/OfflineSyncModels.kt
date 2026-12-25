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
    val invoiceType: String = "TaxInvoice",
    val payments: List<OfflinePaymentLinePayload>,
    val description: String? = null,
    @Contextual val estimatedGrandTotal: BigDecimal = BigDecimal.ZERO,
    @Contextual val totalPaid: BigDecimal = BigDecimal.ZERO,
    val dueDate: String? = null,
)

@Serializable
data class OfflinePaymentLinePayload(
    val paymentMode: String,
    @Contextual val amount: BigDecimal,
    val paymentReference: String? = null,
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
