package com.muhaasib.app.data.repository

import com.muhaasib.app.api.generated.models.ApprovalRequestDto
import com.muhaasib.app.api.generated.models.CreateApprovalBody
import com.muhaasib.app.api.generated.models.CreatePurchaseInvoiceCommand
import com.muhaasib.app.api.generated.models.CreateSupplierCommand
import com.muhaasib.app.api.generated.models.CreateSupplierReturnCommand
import com.muhaasib.app.api.generated.models.DocumentAttachmentDto
import com.muhaasib.app.api.generated.models.FinancialAccountDto
import com.muhaasib.app.api.generated.models.PagedResultOfApprovalRequestDto
import com.muhaasib.app.api.generated.models.PurchaseDto
import com.muhaasib.app.api.generated.models.PurchaseInvoiceDto
import com.muhaasib.app.api.generated.models.PurchaseInvoiceLineDto
import com.muhaasib.app.api.generated.models.PurchaseInvoiceLineInput
import com.muhaasib.app.api.generated.models.PurchaseInvoiceSummaryDto
import com.muhaasib.app.api.generated.models.ReclassifyPurchaseDocumentBody
import com.muhaasib.app.api.generated.models.ReclassifyPurchaseInvoiceBody
import com.muhaasib.app.api.generated.models.RecordSupplierTransactionBody
import com.muhaasib.app.api.generated.models.ReturnLineInput
import com.muhaasib.app.api.generated.models.StockInCommand
import com.muhaasib.app.api.generated.models.StockInResult
import com.muhaasib.app.api.generated.models.UpdateSupplierBody
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.MuhaasibJson
import com.muhaasib.app.core.network.safeApiCall
import com.muhaasib.app.core.network.safeBinaryResponseCall
import com.muhaasib.app.core.network.safeJsonResponseCall
import com.muhaasib.app.core.network.safeVoidApiCall
import com.muhaasib.app.di.IoDispatcher
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.Contextual
import kotlinx.serialization.Serializable
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.MultipartBody
import okhttp3.RequestBody.Companion.toRequestBody
import java.math.BigDecimal
import java.math.RoundingMode
import java.time.OffsetDateTime
import java.util.Locale
import java.util.UUID
import javax.inject.Inject
import javax.inject.Singleton

/**
 * Canonical supplier payment modes aligned with `Muhaasib.Domain.Suppliers.SupplierPaymentMode`.
 */
object SupplierPaymentModes {
    const val CASH = "Cash"
    const val UPI = "UPI"
    const val BANK_TRANSFER = "BankTransfer"
    const val CHEQUE = "Cheque"
    const val CREDIT = "Credit"

    val paidModes: List<String> = listOf(CASH, UPI, BANK_TRANSFER, CHEQUE)
    val allModes: List<String> = listOf(CASH, UPI, BANK_TRANSFER, CHEQUE, CREDIT)

    fun isAccountCompatible(account: FinancialAccountDto, paymentMode: String, branchId: String?): Boolean {
        if (paymentMode.equals(CREDIT, ignoreCase = true)) return false
        return ExpensePaymentModes.isAccountCompatible(account, paymentMode, branchId)
    }
}

/**
 * Canonical manual transaction types aligned with `Muhaasib.Domain.Suppliers.SupplierTransactionType`.
 */
object SupplierTransactionTypes {
    const val PAYMENT = "Payment"
    const val BILL = "Bill"
    const val OPENING_BALANCE = "OpeningBalance"

    val all: List<String> = listOf(PAYMENT, BILL, OPENING_BALANCE)
}

/**
 * Canonical unified ledger entry types aligned with `Muhaasib.Domain.Suppliers.SupplierLedgerEntryType`.
 */
object SupplierLedgerEntryTypes {
    const val BILL = "Bill"
    const val PAYMENT = "Payment"
    const val OPENING_BALANCE = "OpeningBalance"
    const val RETURN_CREDIT = "ReturnCredit"

    val all: List<String> = listOf(BILL, PAYMENT, OPENING_BALANCE, RETURN_CREDIT)
}

/**
 * Canonical return settlement types aligned with `Muhaasib.Domain.Suppliers.SettlementType`.
 */
object SupplierReturnSettlementTypes {
    const val PAYABLE_DEDUCTION = "PayableDeduction"
    const val CASH_REFUND = "CashRefund"
    const val PENDING_CREDIT = "PendingCredit"

    val all: List<String> = listOf(PAYABLE_DEDUCTION, CASH_REFUND, PENDING_CREDIT)
}

/**
 * Canonical purchase document classifications aligned with `Muhaasib.Domain.Purchasing.PurchaseDocumentClassification`.
 */
object PurchaseDocumentClassifications {
    const val INVOICED = "INVOICED"
    const val UNBILLED = "UNBILLED"

    val all: List<String> = listOf(UNBILLED, INVOICED)
}

/**
 * Pure BigDecimal landed-cost allocation preview mirroring `Muhaasib.Domain.Purchasing.LandedCostBreakdown`.
 */
data class LandedCostPreview(
    val baseTotal: BigDecimal,
    val totalLandedCost: BigDecimal,
    val recognizedUnitCost: BigDecimal,
    val outstandingAmount: BigDecimal,
)

object LandedCostMath {
    private val zero = BigDecimal.ZERO.setScale(2, RoundingMode.HALF_UP)

    fun calculate(
        qty: BigDecimal,
        purchaseRate: BigDecimal,
        freight: BigDecimal = BigDecimal.ZERO,
        purchaseDiscount: BigDecimal = BigDecimal.ZERO,
        nonCreditableTax: BigDecimal = BigDecimal.ZERO,
        otherAdjustments: BigDecimal = BigDecimal.ZERO,
        amountPaid: BigDecimal = BigDecimal.ZERO,
    ): LandedCostPreview? {
        if (qty <= BigDecimal.ZERO) return null
        if (purchaseRate < BigDecimal.ZERO || freight < BigDecimal.ZERO ||
            purchaseDiscount < BigDecimal.ZERO || nonCreditableTax < BigDecimal.ZERO
        ) {
            return null
        }
        val baseTotal = purchaseRate.multiply(qty).setScale(2, RoundingMode.HALF_UP)
        val total = baseTotal
            .add(freight)
            .subtract(purchaseDiscount)
            .add(nonCreditableTax)
            .add(otherAdjustments)
            .setScale(2, RoundingMode.HALF_UP)
        if (total < BigDecimal.ZERO) return null
        val unitCost = total.divide(qty, 2, RoundingMode.HALF_UP)
        val paid = amountPaid.setScale(2, RoundingMode.HALF_UP)
        val outstanding = total.subtract(paid).max(zero)
        return LandedCostPreview(
            baseTotal = baseTotal,
            totalLandedCost = total,
            recognizedUnitCost = unitCost,
            outstandingAmount = outstanding,
        )
    }
}

@Serializable
data class SupplierDto(
    val id: String,
    val name: String = "",
    val phone: String? = null,
    val address: String? = null,
    val brandOrCategory: String? = null,
    val notes: String? = null,
    @Contextual val createdAt: OffsetDateTime? = null,
)

@Serializable
data class SupplierPagedResultDto(
    val items: List<SupplierDto> = emptyList(),
    val totalCount: Int = 0,
    val page: Int = 1,
    val pageSize: Int = 50,
)

@Serializable
data class SupplierPayableDto(
    val supplierId: String = "",
    @Contextual val balance: BigDecimal = BigDecimal.ZERO,
)

@Serializable
data class SupplierTransactionDto(
    val id: String,
    val supplierId: String = "",
    val branchId: String? = null,
    val type: String = "",
    @Contextual val amount: BigDecimal = BigDecimal.ZERO,
    val paymentMode: String? = null,
    val referenceNo: String? = null,
    val txnDate: String = "",
    val notes: String? = null,
    val createdBy: String? = null,
    @Contextual val createdAt: OffsetDateTime? = null,
    @Contextual val debit: BigDecimal = BigDecimal.ZERO,
    @Contextual val credit: BigDecimal = BigDecimal.ZERO,
    val paymentAccountId: String? = null,
    val refId: String? = null,
    val approvalRequestId: String? = null,
)

@Serializable
data class SupplierTransactionPagedResultDto(
    val items: List<SupplierTransactionDto> = emptyList(),
    val totalCount: Int = 0,
    val page: Int = 1,
    val pageSize: Int = 50,
)

/**
 * Mirrors backend `PurchaseDto` with `Long?` for unsigned 32-bit PostgreSQL `xmin` `rowVersion`
 * so deserialization never fails when `xmin > Int.MAX_VALUE`.
 */
@Serializable
data class PurchaseItemDto(
    val id: String,
    val branchId: String? = null,
    val productId: String = "",
    @Contextual val qty: BigDecimal = BigDecimal.ZERO,
    @Contextual val purchaseRate: BigDecimal = BigDecimal.ZERO,
    val supplierId: String? = null,
    val supplierName: String? = null,
    val supplierPhone: String? = null,
    val supplierAddress: String? = null,
    val sellerName: String? = null,
    val sellerPhone: String? = null,
    val sellerAddress: String? = null,
    val supplierInvoiceNo: String? = null,
    val purchaseDate: String = "",
    val createdBy: String? = null,
    @Contextual val createdAt: OffsetDateTime? = null,
    val productVariantId: String? = null,
    @Contextual val freight: BigDecimal = BigDecimal.ZERO,
    @Contextual val purchaseDiscount: BigDecimal = BigDecimal.ZERO,
    @Contextual val nonCreditableTax: BigDecimal = BigDecimal.ZERO,
    @Contextual val otherAdjustments: BigDecimal = BigDecimal.ZERO,
    @Contextual val totalLandedCost: BigDecimal = BigDecimal.ZERO,
    @Contextual val recognizedUnitCost: BigDecimal = BigDecimal.ZERO,
    @Contextual val totalAmount: BigDecimal = BigDecimal.ZERO,
    @Contextual val amountPaid: BigDecimal = BigDecimal.ZERO,
    @Contextual val outstandingAmount: BigDecimal = BigDecimal.ZERO,
    val paymentMode: String = SupplierPaymentModes.CREDIT,
    val paymentAccountId: String? = null,
    val documentClassification: String = PurchaseDocumentClassifications.UNBILLED,
    val reclassifiedByUserId: String? = null,
    @Contextual val reclassifiedAt: OffsetDateTime? = null,
    val reclassificationReason: String? = null,
    val supplierPaymentApprovalRequestId: String? = null,
    val rowVersion: Long? = null,
) {
    fun toExpectedRowVersionIntOrNull(): Int? =
        rowVersion?.takeIf { it in 0L..Int.MAX_VALUE.toLong() }?.toInt()
}

@Serializable
data class PurchasePagedResultDto(
    val items: List<PurchaseItemDto> = emptyList(),
    val totalCount: Int = 0,
    val page: Int = 1,
    val pageSize: Int = 50,
)

@Serializable
data class PurchaseInvoiceSummaryItemDto(
    val id: String,
    val branchId: String? = null,
    val supplierId: String? = null,
    val supplierName: String? = null,
    val supplierInvoiceNo: String? = null,
    val financialYear: String = "",
    val purchaseDate: String = "",
    val documentClassification: String = PurchaseDocumentClassifications.UNBILLED,
    val lineCount: Int = 0,
    @Contextual val subtotal: BigDecimal = BigDecimal.ZERO,
    @Contextual val lineDiscountTotal: BigDecimal = BigDecimal.ZERO,
    @Contextual val totalTax: BigDecimal = BigDecimal.ZERO,
    @Contextual val creditableTaxTotal: BigDecimal = BigDecimal.ZERO,
    @Contextual val nonCreditableTaxTotal: BigDecimal = BigDecimal.ZERO,
    @Contextual val totalLandedCost: BigDecimal = BigDecimal.ZERO,
    @Contextual val totalAmount: BigDecimal = BigDecimal.ZERO,
    @Contextual val printedBillTotal: BigDecimal? = null,
    @Contextual val roundOffVariance: BigDecimal? = null,
    @Contextual val amountPaid: BigDecimal = BigDecimal.ZERO,
    @Contextual val outstandingAmount: BigDecimal = BigDecimal.ZERO,
    val paymentMode: String = SupplierPaymentModes.CREDIT,
    val paymentAccountId: String? = null,
    val supplierPaymentApprovalRequestId: String? = null,
    val duplicateOverrideByUserId: String? = null,
    val duplicateOverrideReason: String? = null,
    @Contextual val createdAt: OffsetDateTime? = null,
    val rowVersion: Long? = null,
) {
    fun toExpectedRowVersionIntOrNull(): Int? =
        rowVersion?.takeIf { it in 0L..Int.MAX_VALUE.toLong() }?.toInt()
}

@Serializable
data class PurchaseInvoiceSummaryPagedResultDto(
    val items: List<PurchaseInvoiceSummaryItemDto> = emptyList(),
    val totalCount: Int = 0,
    val page: Int = 1,
    val pageSize: Int = 50,
)

@Serializable
data class PurchaseInvoiceLineDetailDto(
    val id: String,
    val purchaseInvoiceId: String = "",
    val lineNumber: Int = 1,
    val productId: String = "",
    val productName: String? = null,
    val productVariantId: String? = null,
    val variantName: String? = null,
    @Contextual val qty: BigDecimal = BigDecimal.ZERO,
    @Contextual val purchaseRate: BigDecimal = BigDecimal.ZERO,
    @Contextual val lineDiscount: BigDecimal = BigDecimal.ZERO,
    @Contextual val lineSubtotal: BigDecimal = BigDecimal.ZERO,
    val hsnCode: String? = null,
    @Contextual val gstRate: BigDecimal = BigDecimal.ZERO,
    val isTaxCreditable: Boolean = true,
    @Contextual val cgst: BigDecimal = BigDecimal.ZERO,
    @Contextual val sgst: BigDecimal = BigDecimal.ZERO,
    @Contextual val igst: BigDecimal = BigDecimal.ZERO,
    @Contextual val creditableTax: BigDecimal = BigDecimal.ZERO,
    @Contextual val lineNonCreditableTax: BigDecimal = BigDecimal.ZERO,
    @Contextual val allocatedFreight: BigDecimal = BigDecimal.ZERO,
    @Contextual val allocatedPurchaseDiscount: BigDecimal = BigDecimal.ZERO,
    @Contextual val allocatedNonCreditableTax: BigDecimal = BigDecimal.ZERO,
    @Contextual val allocatedOtherAdjustments: BigDecimal = BigDecimal.ZERO,
    @Contextual val nonCreditableTax: BigDecimal = BigDecimal.ZERO,
    @Contextual val totalLandedCost: BigDecimal = BigDecimal.ZERO,
    @Contextual val recognizedUnitCost: BigDecimal = BigDecimal.ZERO,
    @Contextual val totalAmount: BigDecimal = BigDecimal.ZERO,
    @Contextual val newStockQty: BigDecimal = BigDecimal.ZERO,
    @Contextual val pooledAverageCost: BigDecimal = BigDecimal.ZERO,
    val createdImeiIds: List<String>? = null,
)

@Serializable
data class PurchaseInvoiceDetailDto(
    val id: String,
    val branchId: String? = null,
    val supplierId: String? = null,
    val supplierName: String? = null,
    val supplierPhone: String? = null,
    val supplierAddress: String? = null,
    val supplierGstin: String? = null,
    val sellerName: String? = null,
    val sellerPhone: String? = null,
    val sellerAddress: String? = null,
    val supplierInvoiceNo: String? = null,
    val financialYear: String = "",
    val purchaseDate: String = "",
    val documentClassification: String = PurchaseDocumentClassifications.UNBILLED,
    val placeOfSupplyStateCode: String? = null,
    val isInterState: Boolean = false,
    @Contextual val subtotal: BigDecimal = BigDecimal.ZERO,
    @Contextual val lineDiscountTotal: BigDecimal = BigDecimal.ZERO,
    @Contextual val freight: BigDecimal = BigDecimal.ZERO,
    @Contextual val purchaseDiscount: BigDecimal = BigDecimal.ZERO,
    @Contextual val nonCreditableTax: BigDecimal = BigDecimal.ZERO,
    @Contextual val otherAdjustments: BigDecimal = BigDecimal.ZERO,
    @Contextual val creditableTaxTotal: BigDecimal = BigDecimal.ZERO,
    @Contextual val lineNonCreditableTaxTotal: BigDecimal = BigDecimal.ZERO,
    @Contextual val nonCreditableTaxTotal: BigDecimal = BigDecimal.ZERO,
    @Contextual val totalTax: BigDecimal = BigDecimal.ZERO,
    @Contextual val totalCgst: BigDecimal = BigDecimal.ZERO,
    @Contextual val totalSgst: BigDecimal = BigDecimal.ZERO,
    @Contextual val totalIgst: BigDecimal = BigDecimal.ZERO,
    @Contextual val totalLandedCost: BigDecimal = BigDecimal.ZERO,
    @Contextual val totalAmount: BigDecimal = BigDecimal.ZERO,
    @Contextual val printedBillTotal: BigDecimal? = null,
    @Contextual val roundOffVariance: BigDecimal? = null,
    @Contextual val amountPaid: BigDecimal = BigDecimal.ZERO,
    @Contextual val outstandingAmount: BigDecimal = BigDecimal.ZERO,
    val paymentMode: String = SupplierPaymentModes.CREDIT,
    val paymentAccountId: String? = null,
    val supplierPaymentApprovalRequestId: String? = null,
    val reclassifiedByUserId: String? = null,
    @Contextual val reclassifiedAt: OffsetDateTime? = null,
    val reclassificationReason: String? = null,
    val duplicateOverrideByUserId: String? = null,
    @Contextual val duplicateOverrideAt: OffsetDateTime? = null,
    val duplicateOverrideReason: String? = null,
    val createdBy: String? = null,
    @Contextual val createdAt: OffsetDateTime? = null,
    val rowVersion: Long? = null,
    val lines: List<PurchaseInvoiceLineDetailDto> = emptyList(),
) {
    fun toExpectedRowVersionIntOrNull(): Int? =
        rowVersion?.takeIf { it in 0L..Int.MAX_VALUE.toLong() }?.toInt()
}

@Serializable
data class SupplierReturnSummaryItemDto(
    val id: String,
    val branchId: String? = null,
    val returnNumber: String = "",
    val returnDate: String = "",
    val supplierId: String = "",
    val supplierName: String = "",
    @Contextual val totalQty: BigDecimal = BigDecimal.ZERO,
    @Contextual val totalAmount: BigDecimal = BigDecimal.ZERO,
    val settlementType: String = "",
    val reason: String? = null,
    val notes: String? = null,
    val createdBy: String? = null,
    @Contextual val createdAt: OffsetDateTime? = null,
)

@Serializable
data class SupplierReturnPagedResultDto(
    val items: List<SupplierReturnSummaryItemDto> = emptyList(),
    val totalCount: Int = 0,
    val page: Int = 1,
    val pageSize: Int = 50,
)

@Serializable
data class CreatedSupplierReturnDto(
    val returnId: String,
    val returnNumber: String = "",
    @Contextual val totalAmount: BigDecimal = BigDecimal.ZERO,
)

/**
 * Lightweight record representing a supplier return visible in the Returns tab.
 * Unified ledger entries (`ReturnCredit`) come from `GET /api/suppliers/{id}/transactions?type=ReturnCredit`;
 * newly created returns in the current session (including `CashRefund` returns, which intentionally do not
 * post a payable ledger entry) are tracked separately so they can still be printed/archived.
 */
data class SupplierReturnSummary(
    val returnId: String,
    val supplierId: String,
    val supplierName: String,
    val returnNumber: String,
    val returnDate: String,
    val totalAmount: BigDecimal,
    val settlementType: String?,
    val reason: String?,
    val isSessionCreated: Boolean = false,
)

@Serializable
private data class CreatedIdDto(
    val id: String? = null,
)

@Serializable
data class SupplierPaymentApprovalMetadata(
    val supplierId: String? = null,
    val supplierName: String? = null,
    val paymentMode: String? = null,
    val paymentAccountId: String? = null,
    val referenceNo: String? = null,
    val notes: String? = null,
    val source: String? = null,
) {
    fun toJson(): String = MuhaasibJson.instance.encodeToString(serializer(), this)
}

@Singleton
class SuppliersAndPurchasesRepository @Inject constructor(
    private val apiProvider: MuhaasibApiProvider,
    @IoDispatcher private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) {
    // ─── Suppliers ────────────────────────────────────────────────────────────

    suspend fun listSuppliers(
        search: String? = null,
        page: Int = 1,
        pageSize: Int = DEFAULT_PAGE_SIZE,
        expectedGeneration: Long? = null,
    ): AppResult<SupplierPagedResultDto> = withContext(ioDispatcher) {
        safeJsonResponseCall(
            call = {
                apiProvider.suppliersApi(expectedGeneration = expectedGeneration)
                    .suppliersList(
                        search = search?.trim()?.takeIf { it.isNotEmpty() },
                        page = page.coerceAtLeast(1),
                        pageSize = pageSize.coerceIn(1, 100),
                    )
            },
            decode = { raw -> MuhaasibJson.instance.decodeFromString(SupplierPagedResultDto.serializer(), raw) },
        )
    }

    suspend fun getSupplierById(
        id: String,
        expectedGeneration: Long? = null,
    ): AppResult<SupplierDto> = withContext(ioDispatcher) {
        safeJsonResponseCall(
            call = { apiProvider.suppliersApi(expectedGeneration = expectedGeneration).suppliersGetById(id) },
            decode = { raw -> MuhaasibJson.instance.decodeFromString(SupplierDto.serializer(), raw) },
        )
    }

    suspend fun createSupplier(
        name: String,
        phone: String? = null,
        address: String? = null,
        brandOrCategory: String? = null,
        notes: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<String> = withContext(ioDispatcher) {
        val result = safeJsonResponseCall(
            call = {
                apiProvider.suppliersApi(expectedGeneration = expectedGeneration).suppliersCreate(
                    CreateSupplierCommand(
                        name = name.trim(),
                        phone = phone?.trim()?.takeIf { it.isNotEmpty() },
                        address = address?.trim()?.takeIf { it.isNotEmpty() },
                        brandOrCategory = brandOrCategory?.trim()?.takeIf { it.isNotEmpty() },
                        notes = notes?.trim()?.takeIf { it.isNotEmpty() },
                    ),
                )
            },
            decode = { raw -> MuhaasibJson.instance.decodeFromString(CreatedIdDto.serializer(), raw) },
        )
        extractRequiredId(result, "Server did not return the created supplier ID.")
    }

    suspend fun updateSupplier(
        id: String,
        name: String,
        phone: String? = null,
        address: String? = null,
        brandOrCategory: String? = null,
        notes: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<Unit> = withContext(ioDispatcher) {
        safeVoidApiCall {
            apiProvider.suppliersApi(expectedGeneration = expectedGeneration).suppliersUpdate(
                id = id,
                updateSupplierBody = UpdateSupplierBody(
                    name = name.trim(),
                    phone = phone?.trim()?.takeIf { it.isNotEmpty() },
                    address = address?.trim()?.takeIf { it.isNotEmpty() },
                    brandOrCategory = brandOrCategory?.trim()?.takeIf { it.isNotEmpty() },
                    notes = notes?.trim()?.takeIf { it.isNotEmpty() },
                ),
            )
        }
    }

    suspend fun getSupplierPayable(
        id: String,
        expectedGeneration: Long? = null,
    ): AppResult<SupplierPayableDto> = withContext(ioDispatcher) {
        safeJsonResponseCall(
            call = { apiProvider.suppliersApi(expectedGeneration = expectedGeneration).suppliersGetPayable(id) },
            decode = { raw -> MuhaasibJson.instance.decodeFromString(SupplierPayableDto.serializer(), raw) },
        )
    }

    suspend fun getSupplierTransactions(
        supplierId: String,
        fromDate: String? = null,
        toDate: String? = null,
        type: String? = null,
        page: Int = 1,
        pageSize: Int = DEFAULT_PAGE_SIZE,
        expectedGeneration: Long? = null,
    ): AppResult<SupplierTransactionPagedResultDto> = withContext(ioDispatcher) {
        safeJsonResponseCall(
            call = {
                apiProvider.suppliersApi(expectedGeneration = expectedGeneration)
                    .suppliersGetTransactions(
                        id = supplierId,
                        fromDate = fromDate?.trim()?.takeIf { it.isNotEmpty() },
                        toDate = toDate?.trim()?.takeIf { it.isNotEmpty() },
                        type = type?.trim()?.takeIf { it.isNotEmpty() },
                        page = page.coerceAtLeast(1),
                        pageSize = pageSize.coerceIn(1, 100),
                    )
            },
            decode = { raw -> MuhaasibJson.instance.decodeFromString(SupplierTransactionPagedResultDto.serializer(), raw) },
        )
    }

    suspend fun recordSupplierTransaction(
        supplierId: String,
        type: String,
        amount: BigDecimal,
        paymentMode: String? = null,
        referenceNo: String? = null,
        txnDate: String? = null,
        notes: String? = null,
        paymentAccountId: String? = null,
        approvalRequestId: String? = null,
        branchId: String? = null,
        idempotencyKey: String = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
    ): AppResult<String> = withContext(ioDispatcher) {
        val result = safeJsonResponseCall(
            call = {
                apiProvider.suppliersApi(expectedGeneration = expectedGeneration, branchId = branchId)
                    .suppliersRecordTransaction(
                        id = supplierId,
                        idempotencyKey = idempotencyKey,
                        recordSupplierTransactionBody = RecordSupplierTransactionBody(
                            type = type.trim(),
                            amount = amount.setScale(2, RoundingMode.HALF_UP),
                            paymentMode = paymentMode?.trim()?.takeIf { it.isNotEmpty() },
                            referenceNo = referenceNo?.trim()?.takeIf { it.isNotEmpty() },
                            txnDate = txnDate?.trim()?.takeIf { it.isNotEmpty() },
                            notes = notes?.trim()?.takeIf { it.isNotEmpty() },
                            paymentAccountId = paymentAccountId?.trim()?.takeIf { it.isNotEmpty() },
                            approvalRequestId = approvalRequestId?.trim()?.takeIf { it.isNotEmpty() },
                        ),
                    )
            },
            decode = { raw -> MuhaasibJson.instance.decodeFromString(CreatedIdDto.serializer(), raw) },
        )
        extractRequiredId(result, "Server did not return the recorded transaction ID.")
    }

    // ─── Product / Variant / Barcode lookup helpers ───────────────────────────

    suspend fun listAllProductBarcodes(
        @Suppress("UNUSED_PARAMETER") expectedGeneration: Long? = null,
    ): AppResult<List<com.muhaasib.app.api.generated.models.ProductBarcodeDto>> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.productsApi().productsListAllBarcodes()
        }
    }

    suspend fun listProductVariants(
        productId: String,
        @Suppress("UNUSED_PARAMETER") expectedGeneration: Long? = null,
    ): AppResult<List<com.muhaasib.app.api.generated.models.ProductVariantDto>> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.productsApi().productsListVariants(id = productId, isActive = true)
        }
    }

    // ─── Purchase Invoices (multi-line header + lines) ────────────────────────

    suspend fun listPurchaseInvoices(
        supplierId: String? = null,
        branchId: String? = null,
        fromDate: String? = null,
        toDate: String? = null,
        documentClassification: String? = null,
        page: Int = 1,
        pageSize: Int = DEFAULT_PAGE_SIZE,
        expectedGeneration: Long? = null,
    ): AppResult<PurchaseInvoiceSummaryPagedResultDto> = withContext(ioDispatcher) {
        val normalizedClass = documentClassification?.trim()?.uppercase(Locale.ROOT)?.takeIf { it.isNotEmpty() }
        val apiCall = if (normalizedClass == PurchaseDocumentClassifications.UNBILLED) {
            safeApiCall {
                apiProvider.purchasesApi(expectedGeneration = expectedGeneration, branchId = branchId)
                    .purchasesListUnbilledInvoices(
                        supplierId = supplierId?.trim()?.takeIf { it.isNotEmpty() },
                        branchId = branchId?.trim()?.takeIf { it.isNotEmpty() },
                        fromDate = fromDate?.trim()?.takeIf { it.isNotEmpty() },
                        toDate = toDate?.trim()?.takeIf { it.isNotEmpty() },
                        page = page.coerceAtLeast(1),
                        pageSize = pageSize.coerceIn(1, 100),
                    )
            }
        } else {
            safeApiCall {
                apiProvider.purchasesApi(expectedGeneration = expectedGeneration, branchId = branchId)
                    .purchasesListInvoices(
                        supplierId = supplierId?.trim()?.takeIf { it.isNotEmpty() },
                        branchId = branchId?.trim()?.takeIf { it.isNotEmpty() },
                        fromDate = fromDate?.trim()?.takeIf { it.isNotEmpty() },
                        toDate = toDate?.trim()?.takeIf { it.isNotEmpty() },
                        documentClassification = normalizedClass,
                        page = page.coerceAtLeast(1),
                        pageSize = pageSize.coerceIn(1, 100),
                    )
            }
        }
        when (apiCall) {
            is AppResult.Failure -> apiCall
            is AppResult.Success -> AppResult.Success(
                PurchaseInvoiceSummaryPagedResultDto(
                    items = apiCall.value.items.orEmpty().mapNotNull { it.toSummaryItemOrNull() },
                    totalCount = apiCall.value.totalCount ?: 0,
                    page = apiCall.value.page ?: page,
                    pageSize = apiCall.value.pageSize ?: pageSize,
                ),
            )
        }
    }

    suspend fun getPurchaseInvoiceById(
        invoiceId: String,
        expectedGeneration: Long? = null,
    ): AppResult<PurchaseInvoiceDetailDto> = withContext(ioDispatcher) {
        when (
            val res = safeApiCall {
                apiProvider.purchasesApi(expectedGeneration = expectedGeneration)
                    .purchasesGetInvoiceById(id = invoiceId)
            }
        ) {
            is AppResult.Failure -> res
            is AppResult.Success -> res.value.toDetailDtoOrNull()?.let { AppResult.Success(it) }
                ?: AppResult.Failure(ApiError("invalid_response", "Server returned an invalid purchase invoice."))
        }
    }

    suspend fun createPurchaseInvoice(
        branchId: String,
        command: CreatePurchaseInvoiceCommand,
        idempotencyKey: String = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
    ): AppResult<PurchaseInvoiceDetailDto> = withContext(ioDispatcher) {
        when (
            val res = safeApiCall {
                apiProvider.purchasesApi(expectedGeneration = expectedGeneration, branchId = branchId)
                    .purchasesCreateInvoice(
                        createPurchaseInvoiceCommand = command.copy(idempotencyKey = idempotencyKey),
                        idempotencyKey = idempotencyKey,
                    )
            }
        ) {
            is AppResult.Failure -> res
            is AppResult.Success -> res.value.toDetailDtoOrNull()?.let { AppResult.Success(it) }
                ?: AppResult.Failure(ApiError("invalid_response", "Server did not return the created purchase invoice."))
        }
    }

    suspend fun reclassifyPurchaseInvoice(
        invoiceId: String,
        supplierInvoiceNo: String,
        reason: String,
        expectedRowVersion: Int? = null,
        duplicateOverrideReason: String? = null,
        branchId: String? = null,
        idempotencyKey: String = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
    ): AppResult<PurchaseInvoiceDetailDto> = withContext(ioDispatcher) {
        when (
            val res = safeApiCall {
                apiProvider.purchasesApi(expectedGeneration = expectedGeneration, branchId = branchId)
                    .purchasesReclassifyInvoice(
                        id = invoiceId,
                        idempotencyKey = idempotencyKey,
                        reclassifyPurchaseInvoiceBody = ReclassifyPurchaseInvoiceBody(
                            supplierInvoiceNo = supplierInvoiceNo.trim(),
                            reason = reason.trim(),
                            expectedRowVersion = expectedRowVersion,
                            duplicateOverrideReason = duplicateOverrideReason?.trim()?.takeIf { it.isNotEmpty() },
                        ),
                    )
            }
        ) {
            is AppResult.Failure -> res
            is AppResult.Success -> res.value.toDetailDtoOrNull()?.let { AppResult.Success(it) }
                ?: AppResult.Failure(ApiError("invalid_response", "Server returned an invalid reclassified purchase invoice."))
        }
    }

    suspend fun listPurchaseInvoiceAttachments(
        invoiceId: String,
        includeRemoved: Boolean = false,
        expectedGeneration: Long? = null,
    ): AppResult<List<DocumentAttachmentDto>> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.purchasesApi(expectedGeneration = expectedGeneration)
                .purchasesListInvoiceAttachments(id = invoiceId, includeRemoved = includeRemoved)
        }
    }

    suspend fun uploadPurchaseInvoiceAttachment(
        invoiceId: String,
        fileName: String,
        contentType: String,
        bytes: ByteArray,
        branchId: String? = null,
        idempotencyKey: String = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
    ): AppResult<DocumentAttachmentDto> = withContext(ioDispatcher) {
        val canonicalType = contentType.trim().lowercase(Locale.ROOT)
        val validationError = ExpenseAttachmentValidator.validate(bytes, canonicalType)
        if (validationError != null) {
            return@withContext AppResult.Failure(validationError)
        }
        val safeName = ExpenseAttachmentValidator.sanitizeFileName(fileName, canonicalType)
        val part = MultipartBody.Part.createFormData(
            name = "file",
            filename = safeName,
            body = bytes.toRequestBody(canonicalType.toMediaType()),
        )
        safeApiCall {
            apiProvider.purchasesApi(expectedGeneration = expectedGeneration, branchId = branchId)
                .purchasesUploadInvoiceAttachment(
                    id = invoiceId,
                    idempotencyKey = idempotencyKey,
                    file = part,
                )
        }
    }

    // ─── Purchases (legacy single-line wrappers) ──────────────────────────────

    suspend fun listPurchases(
        productId: String? = null,
        branchId: String? = null,
        fromDate: String? = null,
        toDate: String? = null,
        documentClassification: String? = null,
        page: Int = 1,
        pageSize: Int = DEFAULT_PAGE_SIZE,
        expectedGeneration: Long? = null,
    ): AppResult<PurchasePagedResultDto> = withContext(ioDispatcher) {
        val normalizedClass = documentClassification?.trim()?.uppercase(Locale.ROOT)?.takeIf { it.isNotEmpty() }
        if (normalizedClass == PurchaseDocumentClassifications.UNBILLED) {
            return@withContext when (
                val res = safeApiCall {
                    apiProvider.purchasesApi(expectedGeneration = expectedGeneration, branchId = branchId)
                        .purchasesListUnbilled(
                            productId = productId?.trim()?.takeIf { it.isNotEmpty() },
                            branchId = branchId?.trim()?.takeIf { it.isNotEmpty() },
                            fromDate = fromDate?.trim()?.takeIf { it.isNotEmpty() },
                            toDate = toDate?.trim()?.takeIf { it.isNotEmpty() },
                            page = page.coerceAtLeast(1),
                            pageSize = pageSize.coerceIn(1, 100),
                        )
                }
            ) {
                is AppResult.Success -> AppResult.Success(
                    PurchasePagedResultDto(
                        items = res.value.items.orEmpty().mapNotNull { it.toPurchaseItemDtoOrNull() },
                        totalCount = res.value.totalCount ?: 0,
                        page = res.value.page ?: page,
                        pageSize = res.value.pageSize ?: pageSize,
                    ),
                )
                is AppResult.Failure -> res
            }
        }
        safeJsonResponseCall(
            call = {
                apiProvider.purchasesApi(expectedGeneration = expectedGeneration, branchId = branchId)
                    .purchasesList(
                        productId = productId?.trim()?.takeIf { it.isNotEmpty() },
                        branchId = branchId?.trim()?.takeIf { it.isNotEmpty() },
                        fromDate = fromDate?.trim()?.takeIf { it.isNotEmpty() },
                        toDate = toDate?.trim()?.takeIf { it.isNotEmpty() },
                        documentClassification = normalizedClass,
                        page = page.coerceAtLeast(1),
                        pageSize = pageSize.coerceIn(1, 100),
                    )
            },
            decode = { raw -> MuhaasibJson.instance.decodeFromString(PurchasePagedResultDto.serializer(), raw) },
        )
    }

    suspend fun stockInPurchase(
        branchId: String,
        command: StockInCommand,
        idempotencyKey: String = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
    ): AppResult<StockInResult> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.purchasesApi(expectedGeneration = expectedGeneration, branchId = branchId)
                .purchasesStockIn(
                    stockInCommand = command.copy(idempotencyKey = idempotencyKey),
                    idempotencyKey = idempotencyKey,
                )
        }
    }

    suspend fun reclassifyPurchaseDocument(
        purchaseId: String,
        supplierInvoiceNo: String,
        reason: String,
        expectedRowVersion: Int? = null,
        branchId: String? = null,
        idempotencyKey: String = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
    ): AppResult<PurchaseDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.purchasesApi(expectedGeneration = expectedGeneration, branchId = branchId)
                .purchasesReclassifyDocument(
                    id = purchaseId,
                    idempotencyKey = idempotencyKey,
                    reclassifyPurchaseDocumentBody = ReclassifyPurchaseDocumentBody(
                        supplierInvoiceNo = supplierInvoiceNo.trim(),
                        reason = reason.trim(),
                        expectedRowVersion = expectedRowVersion,
                    ),
                )
        }
    }

    suspend fun listPurchaseAttachments(
        purchaseId: String,
        includeRemoved: Boolean = false,
        expectedGeneration: Long? = null,
    ): AppResult<List<DocumentAttachmentDto>> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.purchasesApi(expectedGeneration = expectedGeneration)
                .purchasesListAttachments(id = purchaseId, includeRemoved = includeRemoved)
        }
    }

    suspend fun uploadPurchaseAttachment(
        purchaseId: String,
        fileName: String,
        contentType: String,
        bytes: ByteArray,
        branchId: String? = null,
        idempotencyKey: String = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
    ): AppResult<DocumentAttachmentDto> = withContext(ioDispatcher) {
        val canonicalType = contentType.trim().lowercase(Locale.ROOT)
        val validationError = ExpenseAttachmentValidator.validate(bytes, canonicalType)
        if (validationError != null) {
            return@withContext AppResult.Failure(validationError)
        }
        val safeName = ExpenseAttachmentValidator.sanitizeFileName(fileName, canonicalType)
        val part = MultipartBody.Part.createFormData(
            name = "file",
            filename = safeName,
            body = bytes.toRequestBody(canonicalType.toMediaType()),
        )
        safeApiCall {
            apiProvider.purchasesApi(expectedGeneration = expectedGeneration, branchId = branchId)
                .purchasesUploadAttachment(
                    id = purchaseId,
                    idempotencyKey = idempotencyKey,
                    file = part,
                )
        }
    }

    // ─── Supplier Returns ─────────────────────────────────────────────────────

    suspend fun listSupplierReturns(
        supplierId: String? = null,
        branchId: String? = null,
        settlementType: String? = null,
        fromDate: String? = null,
        toDate: String? = null,
        page: Int = 1,
        pageSize: Int = DEFAULT_PAGE_SIZE,
        expectedGeneration: Long? = null,
    ): AppResult<SupplierReturnPagedResultDto> = withContext(ioDispatcher) {
        when (
            val res = safeApiCall {
                apiProvider.supplierReturnsApi(expectedGeneration = expectedGeneration, branchId = branchId)
                    .supplierReturnsList(
                        supplierId = supplierId?.trim()?.takeIf { it.isNotEmpty() },
                        branchId = branchId?.trim()?.takeIf { it.isNotEmpty() },
                        settlementType = settlementType?.trim()?.takeIf { it.isNotEmpty() },
                        fromDate = fromDate?.trim()?.takeIf { it.isNotEmpty() },
                        toDate = toDate?.trim()?.takeIf { it.isNotEmpty() },
                        page = page.coerceAtLeast(1),
                        pageSize = pageSize.coerceIn(1, 100),
                    )
            }
        ) {
            is AppResult.Failure -> res
            is AppResult.Success -> AppResult.Success(
                SupplierReturnPagedResultDto(
                    items = res.value.items.orEmpty().mapNotNull { dto ->
                        val id = dto.id?.trim()?.takeIf { it.isNotEmpty() } ?: return@mapNotNull null
                        SupplierReturnSummaryItemDto(
                            id = id,
                            branchId = dto.branchId,
                            returnNumber = dto.returnNumber.orEmpty(),
                            returnDate = dto.returnDate.orEmpty(),
                            supplierId = dto.supplierId.orEmpty(),
                            supplierName = dto.supplierName.orEmpty(),
                            totalQty = dto.totalQty ?: BigDecimal.ZERO,
                            totalAmount = dto.totalAmount ?: BigDecimal.ZERO,
                            settlementType = dto.settlementType.orEmpty(),
                            reason = dto.reason,
                            notes = dto.notes,
                            createdBy = dto.createdBy,
                            createdAt = dto.createdAt,
                        )
                    },
                    totalCount = res.value.totalCount ?: 0,
                    page = res.value.page ?: page,
                    pageSize = res.value.pageSize ?: pageSize,
                ),
            )
        }
    }

    suspend fun createSupplierReturn(
        branchId: String,
        supplierId: String,
        returnDate: String,
        lines: List<ReturnLineInput>,
        settlementType: String,
        reason: String? = null,
        notes: String? = null,
        idempotencyKey: String = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
    ): AppResult<CreatedSupplierReturnDto> = withContext(ioDispatcher) {
        safeJsonResponseCall(
            call = {
                apiProvider.supplierReturnsApi(expectedGeneration = expectedGeneration, branchId = branchId)
                    .supplierReturnsCreate(
                        idempotencyKey = idempotencyKey,
                        createSupplierReturnCommand = CreateSupplierReturnCommand(
                            supplierId = supplierId,
                            returnDate = returnDate.trim(),
                            lines = lines,
                            settlementType = settlementType.trim(),
                            reason = reason?.trim()?.takeIf { it.isNotEmpty() },
                            notes = notes?.trim()?.takeIf { it.isNotEmpty() },
                            idempotencyKey = idempotencyKey,
                        ),
                    )
            },
            decode = { raw -> MuhaasibJson.instance.decodeFromString(CreatedSupplierReturnDto.serializer(), raw) },
        )
    }

    suspend fun downloadReturnNotePdf(
        returnId: String,
        branchId: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<ByteArray> = withContext(ioDispatcher) {
        when (
            val result = safeBinaryResponseCall {
                apiProvider.supplierReturnsApi(expectedGeneration = expectedGeneration, branchId = branchId)
                    .supplierReturnsGetReturnNotePdf(id = returnId)
            }
        ) {
            is AppResult.Failure -> result
            is AppResult.Success -> {
                val bytes = result.value
                val isPdf = bytes.size >= 5 &&
                    bytes[0] == 0x25.toByte() &&
                    bytes[1] == 0x50.toByte() &&
                    bytes[2] == 0x44.toByte() &&
                    bytes[3] == 0x46.toByte() &&
                    bytes[4] == 0x2D.toByte()
                if (!isPdf) {
                    AppResult.Failure(
                        ApiError(
                            code = "invalid_pdf_response",
                            message = "Server returned an invalid return note PDF.",
                        ),
                    )
                } else {
                    result
                }
            }
        }
    }

    suspend fun archiveReturnNotePdf(
        returnId: String,
        branchId: String? = null,
        idempotencyKey: String = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
    ): AppResult<DocumentAttachmentDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.supplierReturnsApi(expectedGeneration = expectedGeneration, branchId = branchId)
                .supplierReturnsArchiveReturnNotePdf(id = returnId, idempotencyKey = idempotencyKey)
        }
    }

    // ─── Payment Accounts & Threshold Approvals ───────────────────────────────

    suspend fun listPaymentAccounts(
        branchId: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<List<FinancialAccountDto>> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.cashApi(expectedGeneration = expectedGeneration, branchId = branchId)
                .cashGetAccounts(
                    branchId = branchId?.trim()?.takeIf { it.isNotEmpty() },
                    includeInactive = false,
                )
        }
    }

    suspend fun listSupplierPaymentApprovals(
        decision: String? = ApprovalDecisions.APPROVED,
        branchId: String? = null,
        page: Int = 1,
        pageSize: Int = DEFAULT_PAGE_SIZE,
        expectedGeneration: Long? = null,
    ): AppResult<PagedResultOfApprovalRequestDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.approvalsApi(expectedGeneration = expectedGeneration)
                .approvalsList(
                    decision = decision?.trim()?.takeIf { it.isNotEmpty() },
                    operationType = ApprovalOperationTypes.SUPPLIER_PAYMENT_THRESHOLD,
                    branchId = branchId?.trim()?.takeIf { it.isNotEmpty() },
                    page = page.coerceAtLeast(1),
                    pageSize = pageSize.coerceIn(1, 100),
                )
        }
    }

    suspend fun listAllSupplierPaymentApprovals(
        decision: String? = ApprovalDecisions.APPROVED,
        branchId: String? = null,
        pageSize: Int = 100,
        maxPages: Int = 20,
        expectedGeneration: Long? = null,
    ): AppResult<List<ApprovalRequestDto>> = withContext(ioDispatcher) {
        val all = mutableListOf<ApprovalRequestDto>()
        val seenIds = mutableSetOf<String>()
        var page = 1
        while (page <= maxPages) {
            when (
                val res = listSupplierPaymentApprovals(
                    decision = decision,
                    branchId = branchId,
                    page = page,
                    pageSize = pageSize,
                    expectedGeneration = expectedGeneration,
                )
            ) {
                is AppResult.Failure -> return@withContext res
                is AppResult.Success -> {
                    val items = res.value.items.orEmpty()
                    if (items.isEmpty()) break
                    var added = 0
                    for (item in items) {
                        val id = item.id
                        if (id == null || seenIds.add(id)) {
                            all += item
                            added++
                        }
                    }
                    val totalCount = res.value.totalCount ?: all.size
                    if (all.size >= totalCount || added == 0 || items.size < pageSize) break
                    page++
                }
            }
        }
        AppResult.Success(all)
    }

    suspend fun requestSupplierPaymentApproval(
        amount: BigDecimal,
        supplierId: String?,
        branchId: String?,
        reason: String?,
        metadata: SupplierPaymentApprovalMetadata,
        expectedGeneration: Long? = null,
    ): AppResult<ApprovalRequestDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.approvalsApi(expectedGeneration = expectedGeneration)
                .approvalsCreate(
                    createApprovalBody = CreateApprovalBody(
                        operationType = ApprovalOperationTypes.SUPPLIER_PAYMENT_THRESHOLD,
                        entityType = "Supplier",
                        entityId = supplierId?.trim()?.takeIf { it.isNotEmpty() },
                        branchId = branchId?.trim()?.takeIf { it.isNotEmpty() },
                        requestedValue = amount.setScale(2, RoundingMode.HALF_UP),
                        requestReason = reason?.trim()?.takeIf { it.isNotEmpty() }
                            ?: metadata.notes?.trim()?.takeIf { it.isNotEmpty() }
                            ?: "Over-threshold supplier payment",
                        metadataJson = metadata.toJson(),
                        isOffline = false,
                    ),
                )
        }
    }

    private fun extractRequiredId(result: AppResult<CreatedIdDto>, missingMessage: String): AppResult<String> =
        when (result) {
            is AppResult.Success -> {
                val id = result.value.id?.trim().orEmpty()
                if (id.isEmpty()) {
                    AppResult.Failure(ApiError(code = "invalid_response", message = missingMessage))
                } else {
                    AppResult.Success(id)
                }
            }
            is AppResult.Failure -> result
        }

    companion object {
        const val DEFAULT_PAGE_SIZE = 30
    }
}

private fun PurchaseInvoiceSummaryDto.toSummaryItemOrNull(): PurchaseInvoiceSummaryItemDto? {
    val invoiceId = id?.trim()?.takeIf { it.isNotEmpty() } ?: return null
    return PurchaseInvoiceSummaryItemDto(
        id = invoiceId,
        branchId = branchId,
        supplierId = supplierId,
        supplierName = supplierName,
        supplierInvoiceNo = supplierInvoiceNo,
        financialYear = financialYear.orEmpty(),
        purchaseDate = purchaseDate.orEmpty(),
        documentClassification = documentClassification ?: PurchaseDocumentClassifications.UNBILLED,
        lineCount = lineCount ?: 0,
        subtotal = subtotal ?: BigDecimal.ZERO,
        lineDiscountTotal = lineDiscountTotal ?: BigDecimal.ZERO,
        totalTax = totalTax ?: BigDecimal.ZERO,
        creditableTaxTotal = creditableTaxTotal ?: BigDecimal.ZERO,
        nonCreditableTaxTotal = nonCreditableTaxTotal ?: BigDecimal.ZERO,
        totalLandedCost = totalLandedCost ?: BigDecimal.ZERO,
        totalAmount = totalAmount ?: BigDecimal.ZERO,
        printedBillTotal = printedBillTotal,
        roundOffVariance = roundOffVariance,
        amountPaid = amountPaid ?: BigDecimal.ZERO,
        outstandingAmount = outstandingAmount ?: BigDecimal.ZERO,
        paymentMode = paymentMode ?: SupplierPaymentModes.CREDIT,
        paymentAccountId = paymentAccountId,
        supplierPaymentApprovalRequestId = supplierPaymentApprovalRequestId,
        duplicateOverrideByUserId = duplicateOverrideByUserId,
        duplicateOverrideReason = duplicateOverrideReason,
        createdAt = createdAt,
        rowVersion = rowVersion?.toLong(),
    )
}

private fun PurchaseInvoiceLineDto.toLineDetailOrNull(): PurchaseInvoiceLineDetailDto? {
    val lineId = id?.trim()?.takeIf { it.isNotEmpty() } ?: return null
    return PurchaseInvoiceLineDetailDto(
        id = lineId,
        purchaseInvoiceId = purchaseInvoiceId.orEmpty(),
        lineNumber = lineNumber ?: 1,
        productId = productId.orEmpty(),
        productName = productName,
        productVariantId = productVariantId,
        variantName = variantName,
        qty = qty ?: BigDecimal.ZERO,
        purchaseRate = purchaseRate ?: BigDecimal.ZERO,
        lineDiscount = lineDiscount ?: BigDecimal.ZERO,
        lineSubtotal = lineSubtotal ?: BigDecimal.ZERO,
        hsnCode = hsnCode,
        gstRate = gstRate ?: BigDecimal.ZERO,
        isTaxCreditable = isTaxCreditable ?: true,
        cgst = cgst ?: BigDecimal.ZERO,
        sgst = sgst ?: BigDecimal.ZERO,
        igst = igst ?: BigDecimal.ZERO,
        creditableTax = creditableTax ?: BigDecimal.ZERO,
        lineNonCreditableTax = lineNonCreditableTax ?: BigDecimal.ZERO,
        allocatedFreight = allocatedFreight ?: BigDecimal.ZERO,
        allocatedPurchaseDiscount = allocatedPurchaseDiscount ?: BigDecimal.ZERO,
        allocatedNonCreditableTax = allocatedNonCreditableTax ?: BigDecimal.ZERO,
        allocatedOtherAdjustments = allocatedOtherAdjustments ?: BigDecimal.ZERO,
        nonCreditableTax = nonCreditableTax ?: BigDecimal.ZERO,
        totalLandedCost = totalLandedCost ?: BigDecimal.ZERO,
        recognizedUnitCost = recognizedUnitCost ?: BigDecimal.ZERO,
        totalAmount = totalAmount ?: BigDecimal.ZERO,
        newStockQty = newStockQty ?: BigDecimal.ZERO,
        pooledAverageCost = pooledAverageCost ?: BigDecimal.ZERO,
        createdImeiIds = createdImeiIds,
    )
}

private fun PurchaseInvoiceDto.toDetailDtoOrNull(): PurchaseInvoiceDetailDto? {
    val invoiceId = id?.trim()?.takeIf { it.isNotEmpty() } ?: return null
    return PurchaseInvoiceDetailDto(
        id = invoiceId,
        branchId = branchId,
        supplierId = supplierId,
        supplierName = supplierName,
        supplierPhone = supplierPhone,
        supplierAddress = supplierAddress,
        supplierGstin = supplierGstin,
        sellerName = sellerName,
        sellerPhone = sellerPhone,
        sellerAddress = sellerAddress,
        supplierInvoiceNo = supplierInvoiceNo,
        financialYear = financialYear.orEmpty(),
        purchaseDate = purchaseDate.orEmpty(),
        documentClassification = documentClassification ?: PurchaseDocumentClassifications.UNBILLED,
        placeOfSupplyStateCode = placeOfSupplyStateCode,
        isInterState = isInterState ?: false,
        subtotal = subtotal ?: BigDecimal.ZERO,
        lineDiscountTotal = lineDiscountTotal ?: BigDecimal.ZERO,
        freight = freight ?: BigDecimal.ZERO,
        purchaseDiscount = purchaseDiscount ?: BigDecimal.ZERO,
        nonCreditableTax = nonCreditableTax ?: BigDecimal.ZERO,
        otherAdjustments = otherAdjustments ?: BigDecimal.ZERO,
        creditableTaxTotal = creditableTaxTotal ?: BigDecimal.ZERO,
        lineNonCreditableTaxTotal = lineNonCreditableTaxTotal ?: BigDecimal.ZERO,
        nonCreditableTaxTotal = nonCreditableTaxTotal ?: BigDecimal.ZERO,
        totalTax = totalTax ?: BigDecimal.ZERO,
        totalCgst = totalCgst ?: BigDecimal.ZERO,
        totalSgst = totalSgst ?: BigDecimal.ZERO,
        totalIgst = totalIgst ?: BigDecimal.ZERO,
        totalLandedCost = totalLandedCost ?: BigDecimal.ZERO,
        totalAmount = totalAmount ?: BigDecimal.ZERO,
        printedBillTotal = printedBillTotal,
        roundOffVariance = roundOffVariance,
        amountPaid = amountPaid ?: BigDecimal.ZERO,
        outstandingAmount = outstandingAmount ?: BigDecimal.ZERO,
        paymentMode = paymentMode ?: SupplierPaymentModes.CREDIT,
        paymentAccountId = paymentAccountId,
        supplierPaymentApprovalRequestId = supplierPaymentApprovalRequestId,
        reclassifiedByUserId = reclassifiedByUserId,
        reclassifiedAt = reclassifiedAt,
        reclassificationReason = reclassificationReason,
        duplicateOverrideByUserId = duplicateOverrideByUserId,
        duplicateOverrideAt = duplicateOverrideAt,
        duplicateOverrideReason = duplicateOverrideReason,
        createdBy = createdBy,
        createdAt = createdAt,
        rowVersion = rowVersion?.toLong(),
        lines = lines.orEmpty().mapNotNull { it.toLineDetailOrNull() },
    )
}

private fun PurchaseDto.toPurchaseItemDtoOrNull(): PurchaseItemDto? {
    val purchaseId = id?.trim()?.takeIf { it.isNotEmpty() } ?: return null
    return PurchaseItemDto(
        id = purchaseId,
        branchId = branchId,
        productId = productId.orEmpty(),
        qty = qty ?: BigDecimal.ZERO,
        purchaseRate = purchaseRate ?: BigDecimal.ZERO,
        supplierId = supplierId,
        supplierName = supplierName,
        supplierPhone = supplierPhone,
        supplierAddress = supplierAddress,
        sellerName = sellerName,
        sellerPhone = sellerPhone,
        sellerAddress = sellerAddress,
        supplierInvoiceNo = supplierInvoiceNo,
        purchaseDate = purchaseDate.orEmpty(),
        createdBy = createdBy,
        createdAt = createdAt,
        productVariantId = productVariantId,
        freight = freight ?: BigDecimal.ZERO,
        purchaseDiscount = purchaseDiscount ?: BigDecimal.ZERO,
        nonCreditableTax = nonCreditableTax ?: BigDecimal.ZERO,
        otherAdjustments = otherAdjustments ?: BigDecimal.ZERO,
        totalLandedCost = totalLandedCost ?: BigDecimal.ZERO,
        recognizedUnitCost = recognizedUnitCost ?: BigDecimal.ZERO,
        totalAmount = totalAmount ?: BigDecimal.ZERO,
        amountPaid = amountPaid ?: BigDecimal.ZERO,
        outstandingAmount = outstandingAmount ?: BigDecimal.ZERO,
        paymentMode = paymentMode ?: SupplierPaymentModes.CREDIT,
        paymentAccountId = paymentAccountId,
        documentClassification = documentClassification ?: PurchaseDocumentClassifications.UNBILLED,
        reclassifiedByUserId = reclassifiedByUserId,
        reclassifiedAt = reclassifiedAt,
        reclassificationReason = reclassificationReason,
        supplierPaymentApprovalRequestId = supplierPaymentApprovalRequestId,
        rowVersion = rowVersion?.toLong(),
    )
}
