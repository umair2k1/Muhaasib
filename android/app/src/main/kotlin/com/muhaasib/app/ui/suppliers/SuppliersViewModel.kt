package com.muhaasib.app.ui.suppliers

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.muhaasib.app.api.generated.models.ApprovalRequestDto
import com.muhaasib.app.api.generated.models.CreatePurchaseInvoiceCommand
import com.muhaasib.app.api.generated.models.DocumentAttachmentDto
import com.muhaasib.app.api.generated.models.FinancialAccountDto
import com.muhaasib.app.api.generated.models.HsnReferenceItem
import com.muhaasib.app.api.generated.models.ProductBarcodeDto
import com.muhaasib.app.api.generated.models.PurchaseInvoiceLineInput
import com.muhaasib.app.api.generated.models.ReviewedInvoiceLineInputNewProduct
import com.muhaasib.app.api.generated.models.ReturnLineInput
import com.muhaasib.app.api.generated.models.StockInCommand
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.ClockProvider
import com.muhaasib.app.core.network.NetworkMonitor
import com.muhaasib.app.core.security.SessionVault
import com.muhaasib.app.data.local.ProductCacheEntity
import com.muhaasib.app.data.repository.ApprovalDecisions
import com.muhaasib.app.data.repository.BarcodeRepository
import com.muhaasib.app.data.repository.CatalogueAndInventoryRepository
import com.muhaasib.app.ocr.BoxLabelExtract
import com.muhaasib.app.data.repository.ExpenseAttachmentValidator
import com.muhaasib.app.data.repository.LandedCostMath
import com.muhaasib.app.data.repository.LandedCostPreview
import com.muhaasib.app.data.repository.PurchaseDocumentClassifications
import com.muhaasib.app.data.repository.PurchaseInvoiceDetailDto
import com.muhaasib.app.data.repository.PurchaseInvoiceLineMathInput
import com.muhaasib.app.data.repository.PurchaseInvoiceMath
import com.muhaasib.app.data.repository.PurchaseInvoicePreview
import com.muhaasib.app.data.repository.PurchaseInvoiceSummaryItemDto
import com.muhaasib.app.data.repository.PurchaseItemDto
import com.muhaasib.app.data.repository.SupplierDto
import com.muhaasib.app.data.repository.SupplierPaymentApprovalMetadata
import com.muhaasib.app.data.repository.SupplierPaymentModes
import com.muhaasib.app.data.repository.SupplierReturnSettlementTypes
import com.muhaasib.app.data.repository.SupplierReturnSummary
import com.muhaasib.app.data.repository.SupplierTransactionDto
import com.muhaasib.app.data.repository.SupplierTransactionTypes
import com.muhaasib.app.data.repository.SuppliersAndPurchasesRepository
import com.muhaasib.app.ui.components.parseBoundedNonNegativeMoney
import com.muhaasib.app.ui.components.parsePositivePaymentAmount
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import java.math.BigDecimal
import java.math.RoundingMode
import java.time.Instant
import java.time.LocalDate
import java.time.ZoneId
import java.util.UUID
import javax.inject.Inject

enum class SuppliersTab {
    SUPPLIERS,
    PURCHASES,
    RETURNS,
}

enum class PurchaseClassificationFilter(val apiValue: String?) {
    ALL(null),
    UNBILLED(PurchaseDocumentClassifications.UNBILLED),
    INVOICED(PurchaseDocumentClassifications.INVOICED),
}

enum class SupplierEvent {
    SUPPLIER_CREATED,
    SUPPLIER_UPDATED,
    TRANSACTION_RECORDED,
    PURCHASE_RECORDED,
    PURCHASE_RECORDED_ATTACHMENT_FAILED,
    PURCHASE_RECLASSIFIED,
    ATTACHMENT_UPLOADED,
    APPROVAL_REQUESTED,
    RETURN_CREATED,
    RETURN_PDF_ARCHIVED,
}

data class PendingAttachmentUpload(
    val fileName: String,
    val contentType: String,
    val bytes: ByteArray,
    val branchId: String? = null,
    val idempotencyKey: String = UUID.randomUUID().toString(),
) {
    override fun equals(other: Any?): Boolean {
        if (this === other) return true
        if (other !is PendingAttachmentUpload) return false
        return fileName == other.fileName &&
            contentType == other.contentType &&
            branchId == other.branchId &&
            idempotencyKey == other.idempotencyKey &&
            bytes.contentEquals(other.bytes)
    }

    override fun hashCode(): Int {
        var result = fileName.hashCode()
        result = 31 * result + contentType.hashCode()
        result = 31 * result + (branchId?.hashCode() ?: 0)
        result = 31 * result + idempotencyKey.hashCode()
        result = 31 * result + bytes.contentHashCode()
        return result
    }
}

data class SupplierFormDraft(
    val editingSupplierId: String? = null,
    val name: String = "",
    val phone: String = "",
    val address: String = "",
    val brandOrCategory: String = "",
    val notes: String = "",
    val isSubmitting: Boolean = false,
    val error: ApiError? = null,
)

data class SupplierTransactionDraft(
    val supplierId: String = "",
    val supplierName: String = "",
    val type: String = SupplierTransactionTypes.PAYMENT,
    val amountText: String = "",
    val paymentMode: String = SupplierPaymentModes.CASH,
    val paymentAccountId: String? = null,
    val referenceNo: String = "",
    val txnDate: String = "",
    val notes: String = "",
    val approvalRequestId: String? = null,
    val approvalReason: String = "",
    val branchId: String? = null,
    val idempotencyKey: String = UUID.randomUUID().toString(),
    val isSubmitting: Boolean = false,
    val isRequestingApproval: Boolean = false,
    val needsOwnerApproval: Boolean = false,
    val hasUnresolvedAttempt: Boolean = false,
    val error: ApiError? = null,
)

data class PurchaseFormDraft(
    val productId: String = "",
    val productName: String = "",
    val supplierId: String? = null,
    val supplierName: String = "",
    val supplierPhone: String = "",
    val supplierAddress: String = "",
    val qtyText: String = "1",
    val purchaseRateText: String = "",
    val purchaseDate: String = "",
    val documentClassification: String = PurchaseDocumentClassifications.UNBILLED,
    val supplierInvoiceNo: String = "",
    val freightText: String = "0",
    val purchaseDiscountText: String = "0",
    val nonCreditableTaxText: String = "0",
    val otherAdjustmentsText: String = "0",
    val amountPaidText: String = "0",
    val paymentMode: String = SupplierPaymentModes.CASH,
    val paymentAccountId: String? = null,
    val approvalRequestId: String? = null,
    val approvalReason: String = "",
    val imeisText: String = "",
    val attachment: PendingAttachmentUpload? = null,
    val branchId: String? = null,
    val idempotencyKey: String = UUID.randomUUID().toString(),
    val isSubmitting: Boolean = false,
    val isRequestingApproval: Boolean = false,
    val needsOwnerApproval: Boolean = false,
    val hasUnresolvedAttempt: Boolean = false,
    val error: ApiError? = null,
) {
    val preview: LandedCostPreview?
        get() {
            val qty = com.muhaasib.app.core.uom.QuantityUtils.parseDecimal(qtyText) ?: return null
            val rate = parseBoundedNonNegativeMoney(purchaseRateText) ?: return null
            val freight = parseBoundedNonNegativeMoney(freightText.ifBlank { "0" }) ?: return null
            val discount = parseBoundedNonNegativeMoney(purchaseDiscountText.ifBlank { "0" }) ?: return null
            val tax = parseBoundedNonNegativeMoney(nonCreditableTaxText.ifBlank { "0" }) ?: return null
            val other = parseSignedMoney(otherAdjustmentsText.ifBlank { "0" }) ?: return null
            val paid = parseBoundedNonNegativeMoney(amountPaidText.ifBlank { "0" }) ?: return null
            return LandedCostMath.calculate(
                qty = qty,
                purchaseRate = rate,
                freight = freight,
                purchaseDiscount = discount,
                nonCreditableTax = tax,
                otherAdjustments = other,
                amountPaid = paid,
            )
        }
}

data class ReclassifyPurchaseDraft(
    val purchase: PurchaseItemDto,
    val supplierInvoiceNo: String = "",
    val reason: String = "",
    val branchId: String? = null,
    val idempotencyKey: String = UUID.randomUUID().toString(),
    val isSubmitting: Boolean = false,
    val hasUnresolvedAttempt: Boolean = false,
    val error: ApiError? = null,
)

data class ReturnLineDraft(
    val localId: String = UUID.randomUUID().toString(),
    val productId: String? = null,
    val itemName: String = "",
    val qtyText: String = "1",
    val purchasePriceText: String = "0",
    val returnRateText: String = "0",
    val imeisText: String = "",
)

data class SupplierReturnDraft(
    val supplierId: String = "",
    val returnDate: String = "",
    val settlementType: String = SupplierReturnSettlementTypes.PAYABLE_DEDUCTION,
    val reason: String = "",
    val notes: String = "",
    val lines: List<ReturnLineDraft> = listOf(ReturnLineDraft()),
    val branchId: String? = null,
    val idempotencyKey: String = UUID.randomUUID().toString(),
    val isSubmitting: Boolean = false,
    val hasUnresolvedAttempt: Boolean = false,
    val error: ApiError? = null,
) {
    val estimatedTotal: BigDecimal
        get() = lines.fold(BigDecimal.ZERO) { acc, line ->
            val qty = com.muhaasib.app.core.uom.QuantityUtils.parseDecimal(line.qtyText) ?: return@fold acc
            val rate = parseBoundedNonNegativeMoney(line.returnRateText) ?: return@fold acc
            acc.add(rate.multiply(qty))
        }.setScale(2, RoundingMode.HALF_UP)
}

data class PickerProductItem(
    val productId: String,
    val productName: String,
    val productVariantId: String? = null,
    val variantName: String? = null,
    val sku: String? = null,
    val barcode: String? = null,
    val hsnCode: String? = null,
    val gstRate: BigDecimal = BigDecimal.ZERO,
    val purchasePrice: BigDecimal = BigDecimal.ZERO,
    val unit: String = "pcs",
)

data class PurchaseInvoiceLineDraft(
    val localId: String = UUID.randomUUID().toString(),
    val productId: String = "",
    val productName: String = "",
    val productVariantId: String? = null,
    val variantName: String? = null,
    val qtyText: String = "1",
    val unit: String = "pcs",
    val purchaseRateText: String = "",
    val lineDiscountText: String = "0",
    val hsnCode: String = "",
    val gstRateText: String = "0",
    val isTaxCreditable: Boolean = true,
    val imeisText: String = "",
    val isNewProduct: Boolean = false,
    val newProductName: String = "",
    val newProductCategory: String = "",
    val sellPriceText: String = "",
    val mrpText: String = "",
    val exchangePriceText: String = "",
    val barcode: String = "",
    val lookupSource: String? = null,
    val lookupVerified: Boolean? = null,
    val lookupManufacturer: String? = null,
    val hsnSuggested: Boolean = false,
    val lookupNote: String? = null,
) {
    val isBlankPlaceholder: Boolean
        get() = !isNewProduct && productId.isBlank() && barcode.isBlank() && newProductName.isBlank() && purchaseRateText.isBlank()

    fun toMathInputOrNull(): PurchaseInvoiceLineMathInput? {
        val qty = com.muhaasib.app.core.uom.QuantityUtils.parseDecimal(qtyText) ?: return null
        val rate = parseBoundedNonNegativeMoney(purchaseRateText) ?: return null
        val discount = parseBoundedNonNegativeMoney(lineDiscountText.ifBlank { "0" }) ?: return null
        val gst = parseBoundedNonNegativeMoney(gstRateText.ifBlank { "0" }) ?: return null
        return PurchaseInvoiceLineMathInput(
            qty = qty,
            purchaseRate = rate,
            lineDiscount = discount,
            gstRate = gst,
            isTaxCreditable = isTaxCreditable,
        )
    }
}

data class PurchaseInvoiceFormDraft(
    val supplierId: String? = null,
    val supplierName: String = "",
    val supplierPhone: String = "",
    val supplierAddress: String = "",
    val purchaseDate: String = "",
    val documentClassification: String = PurchaseDocumentClassifications.UNBILLED,
    val supplierInvoiceNo: String = "",
    val lines: List<PurchaseInvoiceLineDraft> = listOf(PurchaseInvoiceLineDraft()),
    val freightText: String = "0",
    val purchaseDiscountText: String = "0",
    val nonCreditableTaxText: String = "0",
    val otherAdjustmentsText: String = "0",
    val printedBillTotalText: String = "",
    val amountPaidText: String = "0",
    val paymentMode: String = SupplierPaymentModes.CASH,
    val paymentAccountId: String? = null,
    val approvalRequestId: String? = null,
    val approvalReason: String = "",
    val duplicateDetected: Boolean = false,
    val duplicateOverrideReason: String = "",
    val attachment: PendingAttachmentUpload? = null,
    val branchId: String? = null,
    val idempotencyKey: String = UUID.randomUUID().toString(),
    val isSubmitting: Boolean = false,
    val isRequestingApproval: Boolean = false,
    val needsOwnerApproval: Boolean = false,
    val hasUnresolvedAttempt: Boolean = false,
    val error: ApiError? = null,
) {
    val preview: PurchaseInvoicePreview?
        get() {
            val mathLines = lines.map { it.toMathInputOrNull() ?: return null }
            val freight = parseBoundedNonNegativeMoney(freightText.ifBlank { "0" }) ?: return null
            val discount = parseBoundedNonNegativeMoney(purchaseDiscountText.ifBlank { "0" }) ?: return null
            val tax = parseBoundedNonNegativeMoney(nonCreditableTaxText.ifBlank { "0" }) ?: return null
            val other = parseSignedMoney(otherAdjustmentsText.ifBlank { "0" }) ?: return null
            val printed = printedBillTotalText.trim().takeIf { it.isNotEmpty() }?.let {
                parseBoundedNonNegativeMoney(it) ?: return null
            }
            val paid = parseBoundedNonNegativeMoney(amountPaidText.ifBlank { "0" }) ?: return null
            return PurchaseInvoiceMath.calculate(
                lines = mathLines,
                freight = freight,
                purchaseDiscount = discount,
                headerNonCreditableTax = tax,
                otherAdjustments = other,
                printedBillTotal = printed,
                amountPaid = paid,
            )
        }
}

data class ReclassifyPurchaseInvoiceDraft(
    val invoice: PurchaseInvoiceDetailDto,
    val supplierInvoiceNo: String = "",
    val reason: String = "",
    val duplicateDetected: Boolean = false,
    val duplicateOverrideReason: String = "",
    val branchId: String? = null,
    val idempotencyKey: String = UUID.randomUUID().toString(),
    val isSubmitting: Boolean = false,
    val hasUnresolvedAttempt: Boolean = false,
    val error: ApiError? = null,
)

data class SuppliersUiState(
    val activeTab: SuppliersTab = SuppliersTab.SUPPLIERS,
    val isOnline: Boolean = true,
    val activeBranchId: String? = null,
    val isOwner: Boolean = false,

    // Suppliers tab
    val supplierSearch: String = "",
    val loadedSuppliersQuery: String? = null,
    val suppliers: List<SupplierDto> = emptyList(),
    val suppliersTotalCount: Int = 0,
    val suppliersPage: Int = 1,
    val isLoadingSuppliers: Boolean = false,
    val suppliersError: ApiError? = null,
    val supplierFormDraft: SupplierFormDraft? = null,

    // Selected supplier detail & ledger
    val selectedSupplier: SupplierDto? = null,
    val selectedSupplierPayable: BigDecimal? = null,
    val selectedSupplierTxns: List<SupplierTransactionDto> = emptyList(),
    val selectedSupplierTxnsTotal: Int = 0,
    val selectedSupplierTxnsPage: Int = 1,
    val ledgerTypeFilter: String? = null,
    val isLoadingSupplierDetail: Boolean = false,
    val supplierDetailError: ApiError? = null,
    val transactionDraft: SupplierTransactionDraft? = null,
    val unresolvedTransactionsBySupplier: Map<String, SupplierTransactionDraft> = emptyMap(),

    // Purchases tab (invoice-level + legacy single-line compatibility)
    val purchaseBranchScoped: Boolean = true,
    val purchaseClassificationFilter: PurchaseClassificationFilter = PurchaseClassificationFilter.ALL,
    val loadedPurchaseInvoicesQueryKey: String? = null,
    val purchaseInvoices: List<PurchaseInvoiceSummaryItemDto> = emptyList(),
    val purchaseInvoicesTotalCount: Int = 0,
    val purchaseInvoicesPage: Int = 1,
    val isLoadingPurchaseInvoices: Boolean = false,
    val purchaseInvoicesError: ApiError? = null,
    val purchaseInvoiceFormDraft: PurchaseInvoiceFormDraft? = null,
    val unresolvedPurchaseInvoiceDraft: PurchaseInvoiceFormDraft? = null,
    val selectedPurchaseInvoice: PurchaseInvoiceDetailDto? = null,
    val selectedPurchaseInvoiceAttachments: List<DocumentAttachmentDto> = emptyList(),
    val isLoadingPurchaseInvoiceAttachments: Boolean = false,
    val isUploadingPurchaseInvoiceAttachment: Boolean = false,
    val failedPurchaseInvoiceAttachment: PendingAttachmentUpload? = null,
    val failedPurchaseInvoiceAttachments: Map<String, PendingAttachmentUpload> = emptyMap(),
    val purchaseInvoiceDetailError: ApiError? = null,
    val reclassifyInvoiceDraft: ReclassifyPurchaseInvoiceDraft? = null,
    val unresolvedReclassifiesByInvoice: Map<String, ReclassifyPurchaseInvoiceDraft> = emptyMap(),
    val pickerQuery: String = "",
    val pickerBarcodes: List<ProductBarcodeDto> = emptyList(),
    val pickerResults: List<PickerProductItem> = emptyList(),
    val isSearchingProducts: Boolean = false,
    val isLookingUpBarcode: Boolean = false,
    val hsnSearchQuery: String = "",
    val hsnResults: List<HsnReferenceItem> = emptyList(),
    val isSearchingHsn: Boolean = false,
    val loadedPurchasesQueryKey: String? = null,
    val purchases: List<PurchaseItemDto> = emptyList(),
    val purchasesTotalCount: Int = 0,
    val purchasesPage: Int = 1,
    val isLoadingPurchases: Boolean = false,
    val purchasesError: ApiError? = null,
    val purchaseFormDraft: PurchaseFormDraft? = null,
    val unresolvedPurchaseDraft: PurchaseFormDraft? = null,
    val selectedPurchase: PurchaseItemDto? = null,
    val selectedPurchaseAttachments: List<DocumentAttachmentDto> = emptyList(),
    val isLoadingPurchaseAttachments: Boolean = false,
    val isUploadingPurchaseAttachment: Boolean = false,
    val failedPurchaseAttachment: PendingAttachmentUpload? = null,
    val failedPurchaseAttachments: Map<String, PendingAttachmentUpload> = emptyMap(),
    val purchaseDetailError: ApiError? = null,
    val reclassifyDraft: ReclassifyPurchaseDraft? = null,
    val unresolvedReclassifiesByPurchase: Map<String, ReclassifyPurchaseDraft> = emptyMap(),

    // Returns tab
    val returnsSupplierId: String? = null,
    val loadedReturnsSupplierId: String? = null,
    val ledgerReturns: List<SupplierReturnSummary> = emptyList(),
    val returnsTotalCount: Int = 0,
    val returnsPage: Int = 1,
    val sessionCreatedReturns: List<SupplierReturnSummary> = emptyList(),
    val isLoadingReturns: Boolean = false,
    val returnsError: ApiError? = null,
    val returnDraft: SupplierReturnDraft? = null,
    val unresolvedReturnDraft: SupplierReturnDraft? = null,
    val busyReturnId: String? = null,
    val archiveIdempotencyKeysByReturnId: Map<String, String> = emptyMap(),

    // Shared reference data
    val products: List<ProductCacheEntity> = emptyList(),
    val isSyncingProducts: Boolean = false,
    val paymentAccounts: List<FinancialAccountDto> = emptyList(),
    val approvedPaymentApprovals: List<ApprovalRequestDto> = emptyList(),
    val pendingPaymentApprovals: List<ApprovalRequestDto> = emptyList(),
    val actionError: ApiError? = null,
) {
    val suppliersHasMore: Boolean
        get() = loadedSuppliersQuery == supplierSearch.trim() && suppliers.size < suppliersTotalCount
    val txnsHasMore: Boolean get() = selectedSupplierTxns.size < selectedSupplierTxnsTotal
    val purchaseInvoicesHasMore: Boolean
        get() = loadedPurchaseInvoicesQueryKey == currentPurchasesQueryKey() && purchaseInvoices.size < purchaseInvoicesTotalCount
    val purchasesHasMore: Boolean
        get() = loadedPurchasesQueryKey == currentPurchasesQueryKey() && purchases.size < purchasesTotalCount
    val returnsHasMore: Boolean
        get() = loadedReturnsSupplierId == returnsSupplierId && ledgerReturns.size < returnsTotalCount

    fun currentPurchasesQueryKey(): String {
        val branchPart = if (purchaseBranchScoped) activeBranchId.orEmpty() else "*"
        return "$branchPart|${purchaseClassificationFilter.name}"
    }

    val visibleReturns: List<SupplierReturnSummary>
        get() {
            val targetId = returnsSupplierId
            val loadedIds = ledgerReturns.map { it.returnId }.toSet()
            val sessionExtras = sessionCreatedReturns.filter {
                it.returnId !in loadedIds && (targetId == null || it.supplierId == targetId)
            }
            return sessionExtras + ledgerReturns
        }

    fun approvedApprovalsForSupplier(supplierId: String?): List<ApprovalRequestDto> =
        approvedPaymentApprovals.filter { req ->
            val entityId = req.entityId?.trim()?.takeIf { it.isNotEmpty() }
            entityId == null || supplierId == null || entityId.equals(supplierId, ignoreCase = true)
        }
}

private val SIGNED_DECIMAL_REGEX = Regex("""^-?(?:\d{1,12}(?:\.\d{0,6})?|\.\d{1,6})$""")
private val MAX_MONEY = BigDecimal("999999999999.99")

internal fun parseSignedMoney(rawText: String): BigDecimal? {
    val trimmed = rawText.trim()
    if (trimmed.isEmpty() || !SIGNED_DECIMAL_REGEX.matches(trimmed)) return null
    val parsed = trimmed.toBigDecimalOrNull() ?: return null
    val rounded = parsed.setScale(2, RoundingMode.HALF_UP)
    if (rounded.abs() > MAX_MONEY) return null
    return rounded
}

internal fun parseImeiList(rawText: String): List<String> =
    rawText
        .split(',', '\n', '\r', ';')
        .map { it.trim() }
        .filter { it.isNotEmpty() }

@HiltViewModel
class SuppliersViewModel @Inject constructor(
    private val repository: SuppliersAndPurchasesRepository,
    private val catalogueRepository: CatalogueAndInventoryRepository,
    private val sessionVault: SessionVault,
    private val networkMonitor: NetworkMonitor,
    private val clock: ClockProvider,
    private val barcodeRepository: BarcodeRepository,
) : ViewModel() {

    private val _uiState = MutableStateFlow(SuppliersUiState())
    val uiState: StateFlow<SuppliersUiState> = _uiState.asStateFlow()

    private val _events = MutableSharedFlow<SupplierEvent>(extraBufferCapacity = 8)
    val events: SharedFlow<SupplierEvent> = _events.asSharedFlow()

    private val _returnNotePdfEvents = MutableSharedFlow<Pair<String, ByteArray>>(extraBufferCapacity = 4)
    val returnNotePdfEvents: SharedFlow<Pair<String, ByteArray>> = _returnNotePdfEvents.asSharedFlow()

    private var suppliersRequestSeq = 0L
    private var supplierDetailRequestSeq = 0L
    private var purchasesRequestSeq = 0L
    private var purchaseInvoicesRequestSeq = 0L
    private var purchaseInvoiceAttachmentsRequestSeq = 0L
    private var pickerSearchSeq = 0L
    private var hsnSearchSeq = 0L
    private var purchaseAttachmentsRequestSeq = 0L
    private var returnsRequestSeq = 0L
    private var referenceRequestSeq = 0L

    init {
        val session = sessionVault.getSession()
        _uiState.update {
            it.copy(
                activeBranchId = session?.activeBranchId,
                isOwner = session?.isOwner == true,
                isOnline = networkMonitor.isOnline.value,
            )
        }
        viewModelScope.launch {
            networkMonitor.isOnline.collect { online ->
                _uiState.update { it.copy(isOnline = online) }
            }
        }
        viewModelScope.launch {
            sessionVault.sessionFlow.collect { sess ->
                val previousBranch = _uiState.value.activeBranchId
                _uiState.update {
                    it.copy(
                        activeBranchId = sess?.activeBranchId,
                        isOwner = sess?.isOwner == true,
                    )
                }
                if (sess != null && sess.activeBranchId != previousBranch) {
                    refreshReferenceData()
                    if (_uiState.value.purchaseBranchScoped) {
                        loadPurchaseInvoices(page = 1, append = false)
                        loadPurchases(page = 1, append = false)
                    }
                }
            }
        }
        viewModelScope.launch {
            catalogueRepository.observeProducts("").collect { cached ->
                _uiState.update { it.copy(products = cached) }
            }
        }
        refreshAll()
    }

    private fun todayDateString(): String =
        Instant.ofEpochMilli(clock.nowEpochMs())
            .atZone(ZoneId.systemDefault())
            .toLocalDate()
            .toString()

    private fun isValidIsoDate(raw: String): Boolean =
        runCatching { LocalDate.parse(raw.trim()) }.isSuccess

    fun selectTab(tab: SuppliersTab) {
        _uiState.update { it.copy(activeTab = tab) }
        when (tab) {
            SuppliersTab.SUPPLIERS -> if (_uiState.value.suppliers.isEmpty()) loadSuppliers(page = 1, append = false)
            SuppliersTab.PURCHASES -> if (_uiState.value.purchaseInvoices.isEmpty()) loadPurchaseInvoices(page = 1, append = false)
            SuppliersTab.RETURNS -> loadReturnsForSelectedSupplier(page = 1, append = false)
        }
    }

    fun refreshAll() {
        loadSuppliers(page = 1, append = false)
        loadPurchaseInvoices(page = 1, append = false)
        loadPurchases(page = 1, append = false)
        refreshReferenceData()
        if (_uiState.value.returnsSupplierId != null) {
            loadReturnsForSelectedSupplier(page = 1, append = false)
        }
        _uiState.value.selectedSupplier?.let { openSupplierDetail(it) }
    }

    fun syncProductsForPicker() {
        val (gen, session) = sessionVault.snapshotWithGeneration()
        if (session == null) return
        _uiState.update { it.copy(isSyncingProducts = true) }
        viewModelScope.launch {
            val res = catalogueRepository.syncProducts()
            if (gen != sessionVault.currentGeneration()) return@launch
            _uiState.update {
                it.copy(
                    isSyncingProducts = false,
                    actionError = if (res is AppResult.Failure) res.error else it.actionError,
                )
            }
        }
    }

    fun refreshReferenceData() {
        val (gen, session) = sessionVault.snapshotWithGeneration()
        if (session == null) return
        val reqId = ++referenceRequestSeq
        val branchId = session.activeBranchId
        viewModelScope.launch {
            val accountsRes = repository.listPaymentAccounts(branchId = branchId, expectedGeneration = gen)
            val approvedRes = repository.listAllSupplierPaymentApprovals(
                decision = ApprovalDecisions.APPROVED,
                expectedGeneration = gen,
            )
            val pendingRes = repository.listAllSupplierPaymentApprovals(
                decision = ApprovalDecisions.PENDING,
                expectedGeneration = gen,
            )
            if (gen != sessionVault.currentGeneration() || reqId != referenceRequestSeq) return@launch
            _uiState.update { current ->
                current.copy(
                    paymentAccounts = if (accountsRes is AppResult.Success) accountsRes.value else current.paymentAccounts,
                    approvedPaymentApprovals = if (approvedRes is AppResult.Success) approvedRes.value else current.approvedPaymentApprovals,
                    pendingPaymentApprovals = if (pendingRes is AppResult.Success) pendingRes.value else current.pendingPaymentApprovals,
                )
            }
        }
    }

    // ─── Suppliers CRUD & Ledger ──────────────────────────────────────────────

    fun updateSupplierSearch(query: String) {
        _uiState.update { it.copy(supplierSearch = query) }
    }

    fun loadSuppliers(page: Int = 1, append: Boolean = false) {
        val (gen, session) = sessionVault.snapshotWithGeneration()
        if (session == null) return
        val reqId = ++suppliersRequestSeq
        val search = _uiState.value.supplierSearch.trim()
        val isNewQuery = !append && _uiState.value.loadedSuppliersQuery != search
        _uiState.update { cur ->
            cur.copy(
                suppliers = if (isNewQuery) emptyList() else cur.suppliers,
                suppliersTotalCount = if (isNewQuery) 0 else cur.suppliersTotalCount,
                suppliersPage = if (isNewQuery) 1 else cur.suppliersPage,
                loadedSuppliersQuery = if (isNewQuery) search else cur.loadedSuppliersQuery,
                isLoadingSuppliers = true,
                suppliersError = null,
            )
        }
        viewModelScope.launch {
            val res = repository.listSuppliers(
                search = search,
                page = page,
                expectedGeneration = gen,
            )
            if (gen != sessionVault.currentGeneration() || reqId != suppliersRequestSeq) return@launch
            when (res) {
                is AppResult.Success -> {
                    val fetched = res.value.items
                    _uiState.update { cur ->
                        val merged = if (append) {
                            (cur.suppliers + fetched).distinctBy { it.id }
                        } else {
                            fetched
                        }
                        val nextReturnsSupplier = cur.returnsSupplierId ?: merged.firstOrNull()?.id
                        cur.copy(
                            suppliers = merged,
                            suppliersTotalCount = res.value.totalCount,
                            suppliersPage = res.value.page,
                            loadedSuppliersQuery = search,
                            isLoadingSuppliers = false,
                            suppliersError = null,
                            returnsSupplierId = nextReturnsSupplier,
                        )
                    }
                    if (_uiState.value.activeTab == SuppliersTab.RETURNS && _uiState.value.returnsSupplierId != null) {
                        loadReturnsForSelectedSupplier(page = 1, append = false)
                    }
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(isLoadingSuppliers = false, suppliersError = res.error)
                }
            }
        }
    }

    fun loadMoreSuppliers() {
        val st = _uiState.value
        if (st.isLoadingSuppliers || !st.suppliersHasMore) return
        loadSuppliers(page = st.suppliersPage + 1, append = true)
    }

    fun openCreateSupplierDialog() {
        _uiState.update { it.copy(supplierFormDraft = SupplierFormDraft()) }
    }

    fun openEditSupplierDialog(supplier: SupplierDto) {
        _uiState.update {
            it.copy(
                supplierFormDraft = SupplierFormDraft(
                    editingSupplierId = supplier.id,
                    name = supplier.name,
                    phone = supplier.phone.orEmpty(),
                    address = supplier.address.orEmpty(),
                    brandOrCategory = supplier.brandOrCategory.orEmpty(),
                    notes = supplier.notes.orEmpty(),
                ),
            )
        }
    }

    fun updateSupplierForm(transform: (SupplierFormDraft) -> SupplierFormDraft) {
        _uiState.update { cur ->
            val draft = cur.supplierFormDraft ?: return@update cur
            if (draft.isSubmitting) return@update cur
            cur.copy(supplierFormDraft = transform(draft).copy(error = null))
        }
    }

    fun dismissSupplierForm() {
        _uiState.update { cur ->
            if (cur.supplierFormDraft?.isSubmitting == true) cur else cur.copy(supplierFormDraft = null)
        }
    }

    fun submitSupplierForm() {
        val draft = _uiState.value.supplierFormDraft ?: return
        if (draft.isSubmitting) return
        if (draft.name.trim().isEmpty()) {
            _uiState.update {
                it.copy(
                    supplierFormDraft = draft.copy(
                        error = ApiError(code = "supplier_name_required", message = "Supplier name is required."),
                    ),
                )
            }
            return
        }
        val (gen, session) = sessionVault.snapshotWithGeneration()
        if (session == null) return
        _uiState.update { it.copy(supplierFormDraft = draft.copy(isSubmitting = true, error = null)) }
        viewModelScope.launch {
            val editingId = draft.editingSupplierId
            val result = if (editingId == null) {
                repository.createSupplier(
                    name = draft.name,
                    phone = draft.phone,
                    address = draft.address,
                    brandOrCategory = draft.brandOrCategory,
                    notes = draft.notes,
                    expectedGeneration = gen,
                )
            } else {
                repository.updateSupplier(
                    id = editingId,
                    name = draft.name,
                    phone = draft.phone,
                    address = draft.address,
                    brandOrCategory = draft.brandOrCategory,
                    notes = draft.notes,
                    expectedGeneration = gen,
                )
            }
            if (gen != sessionVault.currentGeneration()) return@launch
            when (result) {
                is AppResult.Success -> {
                    _uiState.update { it.copy(supplierFormDraft = null) }
                    _events.tryEmit(if (editingId == null) SupplierEvent.SUPPLIER_CREATED else SupplierEvent.SUPPLIER_UPDATED)
                    loadSuppliers(page = 1, append = false)
                    if (editingId != null && _uiState.value.selectedSupplier?.id == editingId) {
                        val expectedDetailSeq = supplierDetailRequestSeq
                        val updated = repository.getSupplierById(editingId, expectedGeneration = gen)
                        if (gen == sessionVault.currentGeneration() &&
                            expectedDetailSeq == supplierDetailRequestSeq &&
                            updated is AppResult.Success
                        ) {
                            _uiState.update { cur ->
                                if (cur.selectedSupplier?.id == editingId) {
                                    cur.copy(selectedSupplier = updated.value)
                                } else {
                                    cur
                                }
                            }
                        }
                    }
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(supplierFormDraft = draft.copy(isSubmitting = false, error = result.error))
                }
            }
        }
    }

    fun openSupplierDetail(supplier: SupplierDto, typeFilter: String? = _uiState.value.ledgerTypeFilter) {
        val (gen, session) = sessionVault.snapshotWithGeneration()
        if (session == null) return
        val reqId = ++supplierDetailRequestSeq
        _uiState.update {
            it.copy(
                selectedSupplier = supplier,
                ledgerTypeFilter = typeFilter,
                isLoadingSupplierDetail = true,
                supplierDetailError = null,
            )
        }
        viewModelScope.launch {
            val detailRes = repository.getSupplierById(supplier.id, expectedGeneration = gen)
            val payableRes = repository.getSupplierPayable(supplier.id, expectedGeneration = gen)
            val txnsRes = repository.getSupplierTransactions(
                supplierId = supplier.id,
                type = typeFilter,
                page = 1,
                expectedGeneration = gen,
            )
            if (gen != sessionVault.currentGeneration() || reqId != supplierDetailRequestSeq) return@launch
            val firstError = listOfNotNull(
                (detailRes as? AppResult.Failure)?.error,
                (payableRes as? AppResult.Failure)?.error,
                (txnsRes as? AppResult.Failure)?.error,
            ).firstOrNull()
            _uiState.update { cur ->
                cur.copy(
                    selectedSupplier = if (detailRes is AppResult.Success) detailRes.value else supplier,
                    selectedSupplierPayable = if (payableRes is AppResult.Success) payableRes.value.balance else cur.selectedSupplierPayable,
                    selectedSupplierTxns = if (txnsRes is AppResult.Success) txnsRes.value.items else emptyList(),
                    selectedSupplierTxnsTotal = if (txnsRes is AppResult.Success) txnsRes.value.totalCount else 0,
                    selectedSupplierTxnsPage = if (txnsRes is AppResult.Success) txnsRes.value.page else 1,
                    isLoadingSupplierDetail = false,
                    supplierDetailError = firstError,
                )
            }
        }
    }

    fun setLedgerTypeFilter(type: String?) {
        val supplier = _uiState.value.selectedSupplier ?: return
        openSupplierDetail(supplier, typeFilter = type)
    }

    fun loadMoreSupplierTransactions() {
        val st = _uiState.value
        val supplier = st.selectedSupplier ?: return
        if (st.isLoadingSupplierDetail || !st.txnsHasMore) return
        val (gen, session) = sessionVault.snapshotWithGeneration()
        if (session == null) return
        val reqId = ++supplierDetailRequestSeq
        _uiState.update { it.copy(isLoadingSupplierDetail = true) }
        viewModelScope.launch {
            val res = repository.getSupplierTransactions(
                supplierId = supplier.id,
                type = st.ledgerTypeFilter,
                page = st.selectedSupplierTxnsPage + 1,
                expectedGeneration = gen,
            )
            if (gen != sessionVault.currentGeneration() || reqId != supplierDetailRequestSeq) return@launch
            when (res) {
                is AppResult.Success -> _uiState.update { cur ->
                    cur.copy(
                        selectedSupplierTxns = (cur.selectedSupplierTxns + res.value.items).distinctBy { it.id },
                        selectedSupplierTxnsTotal = res.value.totalCount,
                        selectedSupplierTxnsPage = res.value.page,
                        isLoadingSupplierDetail = false,
                    )
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(isLoadingSupplierDetail = false, supplierDetailError = res.error)
                }
            }
        }
    }

    fun closeSupplierDetail() {
        supplierDetailRequestSeq++
        _uiState.update {
            it.copy(
                selectedSupplier = null,
                selectedSupplierPayable = null,
                selectedSupplierTxns = emptyList(),
                selectedSupplierTxnsTotal = 0,
                supplierDetailError = null,
                ledgerTypeFilter = null,
            )
        }
    }

    // ─── Supplier Payment / Bill / Opening Balance ────────────────────────────

    fun openRecordTransactionDialog(supplier: SupplierDto, initialType: String = SupplierTransactionTypes.PAYMENT) {
        refreshReferenceData()
        _uiState.update { cur ->
            val restored = cur.unresolvedTransactionsBySupplier[supplier.id]
            cur.copy(
                transactionDraft = restored ?: SupplierTransactionDraft(
                    supplierId = supplier.id,
                    supplierName = supplier.name,
                    type = initialType,
                    txnDate = todayDateString(),
                    branchId = cur.activeBranchId,
                ),
            )
        }
    }

    fun updateTransactionDraft(transform: (SupplierTransactionDraft) -> SupplierTransactionDraft) {
        _uiState.update { cur ->
            val draft = cur.transactionDraft ?: return@update cur
            if (draft.isSubmitting || draft.isRequestingApproval || draft.hasUnresolvedAttempt) return@update cur
            cur.copy(transactionDraft = transform(draft).copy(error = null))
        }
    }

    fun dismissTransactionDialog() {
        _uiState.update { cur ->
            val draft = cur.transactionDraft ?: return@update cur
            if (draft.isSubmitting || draft.isRequestingApproval) return@update cur
            val nextUnresolved = if (draft.hasUnresolvedAttempt) {
                cur.unresolvedTransactionsBySupplier + (draft.supplierId to draft)
            } else {
                cur.unresolvedTransactionsBySupplier - draft.supplierId
            }
            cur.copy(transactionDraft = null, unresolvedTransactionsBySupplier = nextUnresolved)
        }
    }

    fun discardTransactionRetryAttempt() {
        _uiState.update { cur ->
            val draft = cur.transactionDraft ?: return@update cur
            if (draft.isSubmitting || draft.isRequestingApproval) return@update cur
            cur.copy(
                transactionDraft = draft.copy(
                    idempotencyKey = UUID.randomUUID().toString(),
                    hasUnresolvedAttempt = false,
                    branchId = cur.activeBranchId,
                    error = null,
                ),
                unresolvedTransactionsBySupplier = cur.unresolvedTransactionsBySupplier - draft.supplierId,
            )
        }
    }

    fun submitTransaction() {
        val draft = _uiState.value.transactionDraft ?: return
        if (draft.isSubmitting || draft.isRequestingApproval) return
        val amount = parsePositivePaymentAmount(draft.amountText)
        if (amount == null) {
            _uiState.update {
                it.copy(
                    transactionDraft = draft.copy(
                        error = ApiError(code = "invalid_amount", message = "Enter a positive amount."),
                    ),
                )
            }
            return
        }
        val txnDate = draft.txnDate.trim().ifEmpty { todayDateString() }
        if (!isValidIsoDate(txnDate)) {
            _uiState.update {
                it.copy(
                    transactionDraft = draft.copy(
                        error = ApiError(code = "invalid_date", message = "Enter date in YYYY-MM-DD format."),
                    ),
                )
            }
            return
        }
        val isPayment = draft.type == SupplierTransactionTypes.PAYMENT
        if (isPayment && draft.paymentMode !in SupplierPaymentModes.paidModes) {
            _uiState.update {
                it.copy(
                    transactionDraft = draft.copy(
                        error = ApiError(code = "invalid_payment_mode", message = "Select a valid payment mode."),
                    ),
                )
            }
            return
        }
        val (gen, session) = sessionVault.snapshotWithGeneration()
        if (session == null) return
        val pinnedBranch = draft.branchId ?: session.activeBranchId
        val frozenDraft = draft.copy(branchId = pinnedBranch, isSubmitting = true, error = null)
        _uiState.update { it.copy(transactionDraft = frozenDraft) }
        viewModelScope.launch {
            val res = repository.recordSupplierTransaction(
                supplierId = frozenDraft.supplierId,
                type = frozenDraft.type,
                amount = amount,
                paymentMode = if (isPayment) frozenDraft.paymentMode else null,
                referenceNo = frozenDraft.referenceNo,
                txnDate = txnDate,
                notes = frozenDraft.notes,
                paymentAccountId = if (isPayment) frozenDraft.paymentAccountId else null,
                approvalRequestId = if (isPayment) frozenDraft.approvalRequestId else null,
                branchId = pinnedBranch,
                idempotencyKey = frozenDraft.idempotencyKey,
                expectedGeneration = gen,
            )
            if (gen != sessionVault.currentGeneration()) return@launch
            when (res) {
                is AppResult.Success -> {
                    _uiState.update { cur ->
                        cur.copy(
                            transactionDraft = null,
                            unresolvedTransactionsBySupplier = cur.unresolvedTransactionsBySupplier - frozenDraft.supplierId,
                        )
                    }
                    _events.tryEmit(SupplierEvent.TRANSACTION_RECORDED)
                    refreshReferenceData()
                    _uiState.value.selectedSupplier?.takeIf { it.id == frozenDraft.supplierId }?.let {
                        openSupplierDetail(it)
                    }
                }
                is AppResult.Failure -> {
                    val needsApproval = res.error.code == "supplier_payment_approval_required"
                    val rotateKey = res.error.isDefinitivePreCommitRejection()
                    val updatedDraft = frozenDraft.copy(
                        isSubmitting = false,
                        needsOwnerApproval = needsApproval || frozenDraft.needsOwnerApproval,
                        hasUnresolvedAttempt = !rotateKey,
                        idempotencyKey = if (rotateKey) UUID.randomUUID().toString() else frozenDraft.idempotencyKey,
                        error = res.error,
                    )
                    _uiState.update { cur ->
                        cur.copy(
                            transactionDraft = updatedDraft,
                            unresolvedTransactionsBySupplier = if (updatedDraft.hasUnresolvedAttempt) {
                                cur.unresolvedTransactionsBySupplier + (updatedDraft.supplierId to updatedDraft)
                            } else {
                                cur.unresolvedTransactionsBySupplier - updatedDraft.supplierId
                            },
                        )
                    }
                }
            }
        }
    }

    fun requestApprovalForTransactionDraft() {
        val draft = _uiState.value.transactionDraft ?: return
        if (draft.isRequestingApproval || draft.isSubmitting) return
        val amount = parsePositivePaymentAmount(draft.amountText) ?: run {
            _uiState.update {
                it.copy(
                    transactionDraft = draft.copy(
                        error = ApiError(code = "invalid_amount", message = "Enter a valid positive payment amount first."),
                    ),
                )
            }
            return
        }
        val (gen, session) = sessionVault.snapshotWithGeneration()
        if (session == null) return
        _uiState.update { it.copy(transactionDraft = draft.copy(isRequestingApproval = true, error = null)) }
        viewModelScope.launch {
            val res = repository.requestSupplierPaymentApproval(
                amount = amount,
                supplierId = draft.supplierId,
                branchId = draft.branchId ?: session.activeBranchId,
                reason = draft.approvalReason.ifBlank { "Supplier payment to ${draft.supplierName}" },
                metadata = SupplierPaymentApprovalMetadata(
                    supplierId = draft.supplierId,
                    supplierName = draft.supplierName,
                    paymentMode = draft.paymentMode,
                    paymentAccountId = draft.paymentAccountId,
                    referenceNo = draft.referenceNo.ifBlank { null },
                    notes = draft.notes.ifBlank { null },
                    source = "supplier_transaction",
                ),
                expectedGeneration = gen,
            )
            if (gen != sessionVault.currentGeneration()) return@launch
            when (res) {
                is AppResult.Success -> {
                    _uiState.update {
                        it.copy(
                            transactionDraft = draft.copy(
                                isRequestingApproval = false,
                                needsOwnerApproval = true,
                                error = null,
                            ),
                        )
                    }
                    _events.tryEmit(SupplierEvent.APPROVAL_REQUESTED)
                    refreshReferenceData()
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(transactionDraft = draft.copy(isRequestingApproval = false, error = res.error))
                }
            }
        }
    }

    // ─── Purchases ────────────────────────────────────────────────────────────

    fun setPurchaseBranchScoped(scoped: Boolean) {
        if (_uiState.value.purchaseBranchScoped == scoped) return
        _uiState.update { it.copy(purchaseBranchScoped = scoped) }
        loadPurchaseInvoices(page = 1, append = false)
        loadPurchases(page = 1, append = false)
    }

    fun setPurchaseClassificationFilter(filter: PurchaseClassificationFilter) {
        if (_uiState.value.purchaseClassificationFilter == filter) return
        _uiState.update { it.copy(purchaseClassificationFilter = filter) }
        loadPurchaseInvoices(page = 1, append = false)
        loadPurchases(page = 1, append = false)
    }

    // ─── Multi-line Purchase Invoices ─────────────────────────────────────────

    fun loadPurchaseInvoices(page: Int = 1, append: Boolean = false) {
        val (gen, session) = sessionVault.snapshotWithGeneration()
        if (session == null) return
        val reqId = ++purchaseInvoicesRequestSeq
        val st = _uiState.value
        val queryKey = st.currentPurchasesQueryKey()
        val isNewQuery = !append && st.loadedPurchaseInvoicesQueryKey != queryKey
        val branchFilter = if (st.purchaseBranchScoped) session.activeBranchId else null
        _uiState.update { cur ->
            cur.copy(
                purchaseInvoices = if (isNewQuery) emptyList() else cur.purchaseInvoices,
                purchaseInvoicesTotalCount = if (isNewQuery) 0 else cur.purchaseInvoicesTotalCount,
                purchaseInvoicesPage = if (isNewQuery) 1 else cur.purchaseInvoicesPage,
                loadedPurchaseInvoicesQueryKey = if (isNewQuery) queryKey else cur.loadedPurchaseInvoicesQueryKey,
                isLoadingPurchaseInvoices = true,
                purchaseInvoicesError = null,
            )
        }
        viewModelScope.launch {
            val res = repository.listPurchaseInvoices(
                branchId = branchFilter,
                documentClassification = st.purchaseClassificationFilter.apiValue,
                page = page,
                expectedGeneration = gen,
            )
            if (gen != sessionVault.currentGeneration() || reqId != purchaseInvoicesRequestSeq) return@launch
            when (res) {
                is AppResult.Success -> _uiState.update { cur ->
                    val merged = if (append) {
                        (cur.purchaseInvoices + res.value.items).distinctBy { it.id }
                    } else {
                        res.value.items
                    }
                    cur.copy(
                        purchaseInvoices = merged,
                        purchaseInvoicesTotalCount = res.value.totalCount,
                        purchaseInvoicesPage = res.value.page,
                        loadedPurchaseInvoicesQueryKey = queryKey,
                        isLoadingPurchaseInvoices = false,
                        purchaseInvoicesError = null,
                    )
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(isLoadingPurchaseInvoices = false, purchaseInvoicesError = res.error)
                }
            }
        }
    }

    fun loadMorePurchaseInvoices() {
        val st = _uiState.value
        if (st.isLoadingPurchaseInvoices || !st.purchaseInvoicesHasMore) return
        loadPurchaseInvoices(page = st.purchaseInvoicesPage + 1, append = true)
    }

    fun openNewPurchaseInvoiceDialog() {
        refreshReferenceData()
        val unresolved = _uiState.value.unresolvedPurchaseInvoiceDraft
        if (unresolved != null) {
            _uiState.update { it.copy(purchaseInvoiceFormDraft = unresolved) }
            return
        }
        if (_uiState.value.products.isEmpty()) {
            syncProductsForPicker()
        }
        refreshPickerBarcodes()
        _uiState.update { cur ->
            cur.copy(
                purchaseInvoiceFormDraft = PurchaseInvoiceFormDraft(
                    purchaseDate = todayDateString(),
                    branchId = cur.activeBranchId,
                    lines = listOf(PurchaseInvoiceLineDraft()),
                ),
            )
        }
        searchProductsForPicker("")
    }

    private fun refreshPickerBarcodes() {
        val (gen, session) = sessionVault.snapshotWithGeneration()
        if (session == null || !_uiState.value.isOnline) return
        viewModelScope.launch {
            val res = repository.listAllProductBarcodes(expectedGeneration = gen)
            if (gen != sessionVault.currentGeneration()) return@launch
            if (res is AppResult.Success) {
                _uiState.update { it.copy(pickerBarcodes = res.value) }
            }
        }
    }

    fun searchProductsForPicker(query: String) {
        val trimmed = query.trim()
        val seq = ++pickerSearchSeq
        val curState = _uiState.value
        val localMatches = buildLocalPickerItems(trimmed, curState.products, curState.pickerBarcodes)
        _uiState.update {
            it.copy(
                pickerQuery = query,
                pickerResults = localMatches,
                isSearchingProducts = trimmed.isNotEmpty() && curState.isOnline,
            )
        }
        if (trimmed.isEmpty() || !curState.isOnline) return
        val (gen, session) = sessionVault.snapshotWithGeneration()
        if (session == null) return
        viewModelScope.launch {
            val merged = localMatches.toMutableList()
            val seen = merged.map { "${it.productId}|${it.productVariantId.orEmpty()}" }.toMutableSet()
            val matchedProductIds = localMatches.map { it.productId }.distinct().take(5)
            for (productId in matchedProductIds) {
                val product = curState.products.find { it.id == productId } ?: continue
                val varRes = repository.listProductVariants(productId, expectedGeneration = gen)
                if (gen != sessionVault.currentGeneration() || seq != pickerSearchSeq) return@launch
                if (varRes is AppResult.Success) {
                    varRes.value.forEach { variant ->
                        val vId = variant.id?.takeIf { it.isNotBlank() } ?: return@forEach
                        val sku = variant.sku.orEmpty()
                        val vName = variant.name.orEmpty()
                        val matchesQuery = product.name.contains(trimmed, ignoreCase = true) ||
                            sku.contains(trimmed, ignoreCase = true) ||
                            vName.contains(trimmed, ignoreCase = true) ||
                            curState.pickerBarcodes.any {
                                it.productVariantId == vId && (it.barcode?.contains(trimmed, ignoreCase = true) == true)
                            }
                        if (matchesQuery && seen.add("$productId|$vId")) {
                            merged += PickerProductItem(
                                productId = productId,
                                productName = product.name,
                                productVariantId = vId,
                                variantName = vName,
                                sku = sku.takeIf { it.isNotBlank() },
                                hsnCode = product.hsnCode,
                                gstRate = product.gstRate,
                                purchasePrice = variant.purchasePrice ?: product.purchasePrice,
                                unit = variant.unitOfMeasure ?: product.unitOfMeasure,
                            )
                        }
                    }
                }
            }
            if (gen != sessionVault.currentGeneration() || seq != pickerSearchSeq) return@launch
            _uiState.update { it.copy(pickerResults = merged, isSearchingProducts = false) }
        }
    }

    private fun buildLocalPickerItems(
        query: String,
        products: List<ProductCacheEntity>,
        barcodes: List<ProductBarcodeDto>,
    ): List<PickerProductItem> {
        val barcodeHits = if (query.isEmpty()) {
            emptyList()
        } else {
            barcodes.filter {
                it.barcode?.contains(query, ignoreCase = true) == true ||
                    it.sku?.contains(query, ignoreCase = true) == true ||
                    it.variantName?.contains(query, ignoreCase = true) == true ||
                    it.productName?.contains(query, ignoreCase = true) == true
            }
        }
        val items = mutableListOf<PickerProductItem>()
        val seen = mutableSetOf<String>()

        barcodeHits.forEach { b ->
            val pId = b.productId?.takeIf { it.isNotBlank() } ?: return@forEach
            val vId = b.productVariantId?.takeIf { it.isNotBlank() }
            if (!seen.add("$pId|${vId.orEmpty()}")) return@forEach
            val product = products.find { it.id == pId }
            items += PickerProductItem(
                productId = pId,
                productName = b.productName ?: product?.name.orEmpty(),
                productVariantId = vId,
                variantName = b.variantName,
                sku = b.sku,
                barcode = b.barcode,
                hsnCode = product?.hsnCode,
                gstRate = product?.gstRate ?: BigDecimal.ZERO,
                purchasePrice = product?.purchasePrice ?: BigDecimal.ZERO,
                unit = product?.unitOfMeasure ?: "pcs",
            )
        }

        products.filter { p ->
            query.isEmpty() ||
                p.name.contains(query, ignoreCase = true) ||
                p.category.contains(query, ignoreCase = true) ||
                (p.hsnCode?.contains(query, ignoreCase = true) == true)
        }.take(40).forEach { p ->
            if (seen.add("${p.id}|")) {
                items += PickerProductItem(
                    productId = p.id,
                    productName = p.name,
                    hsnCode = p.hsnCode,
                    gstRate = p.gstRate,
                    purchasePrice = p.purchasePrice,
                    unit = p.unitOfMeasure,
                )
            }
        }
        return items
    }

    fun updatePurchaseInvoiceDraft(transform: (PurchaseInvoiceFormDraft) -> PurchaseInvoiceFormDraft) {
        _uiState.update { cur ->
            val draft = cur.purchaseInvoiceFormDraft ?: return@update cur
            if (draft.isSubmitting || draft.isRequestingApproval || draft.hasUnresolvedAttempt) return@update cur
            cur.copy(purchaseInvoiceFormDraft = transform(draft).copy(error = null))
        }
    }

    fun addPurchaseInvoiceLine() {
        updatePurchaseInvoiceDraft { it.copy(lines = it.lines + PurchaseInvoiceLineDraft()) }
    }

    fun removePurchaseInvoiceLine(localId: String) {
        updatePurchaseInvoiceDraft { draft ->
            if (draft.lines.size <= 1) draft
            else draft.copy(lines = draft.lines.filterNot { l -> l.localId == localId })
        }
    }

    fun updatePurchaseInvoiceLine(localId: String, transform: (PurchaseInvoiceLineDraft) -> PurchaseInvoiceLineDraft) {
        updatePurchaseInvoiceDraft { draft ->
            draft.copy(
                lines = draft.lines.map { line -> if (line.localId == localId) transform(line) else line },
            )
        }
    }

    fun selectProductForInvoiceLine(localId: String, item: PickerProductItem) {
        updatePurchaseInvoiceLine(localId) { line ->
            line.copy(
                productId = item.productId,
                productName = item.productName,
                productVariantId = item.productVariantId,
                variantName = item.variantName,
                purchaseRateText = item.purchasePrice.stripTrailingZeros().toPlainString(),
                hsnCode = item.hsnCode.orEmpty(),
                gstRateText = item.gstRate.stripTrailingZeros().toPlainString(),
                unit = item.unit.ifBlank { "pcs" },
                isNewProduct = false,
                newProductName = "",
                newProductCategory = "",
                sellPriceText = "",
                mrpText = "",
                exchangePriceText = "",
                barcode = item.barcode.orEmpty(),
                lookupSource = null,
                lookupVerified = null,
                lookupManufacturer = null,
                hsnSuggested = false,
                lookupNote = null,
            )
        }
    }

    fun startNewProductForInvoiceLine(localId: String, initialName: String = "") {
        updatePurchaseInvoiceLine(localId) { line ->
            line.copy(
                productId = "",
                productName = "",
                productVariantId = null,
                variantName = null,
                isNewProduct = true,
                newProductName = initialName.trim().ifEmpty { line.newProductName },
                lookupSource = null,
                lookupVerified = null,
                lookupManufacturer = null,
                hsnSuggested = false,
                lookupNote = null,
            )
        }
    }

    fun applyBoxLabelOcrResult(localId: String, extract: BoxLabelExtract) {
        updatePurchaseInvoiceLine(localId) { line ->
            line.copy(
                isNewProduct = true,
                newProductName = extract.suggestedName?.takeIf { it.isNotBlank() } ?: line.newProductName,
                mrpText = extract.suggestedMrp?.stripTrailingZeros()?.toPlainString() ?: line.mrpText,
                hsnCode = extract.suggestedHsnCode?.takeIf { it.isNotBlank() } ?: line.hsnCode,
                gstRateText = extract.suggestedGstRate?.stripTrailingZeros()?.toPlainString() ?: line.gstRateText,
                hsnSuggested = extract.suggestedHsnCode != null || line.hsnSuggested,
                lookupNote = null,
            )
        }
    }

    fun searchHsnCodes(query: String) {
        val trimmed = query.trim()
        val seq = ++hsnSearchSeq
        val gen = sessionVault.currentGeneration()
        _uiState.update { it.copy(hsnSearchQuery = query, isSearchingHsn = true) }
        viewModelScope.launch {
            val res = barcodeRepository.searchHsn(trimmed, limit = 25)
            if (gen != sessionVault.currentGeneration() || seq != hsnSearchSeq) return@launch
            when (res) {
                is AppResult.Success -> _uiState.update { it.copy(hsnResults = res.value, isSearchingHsn = false) }
                is AppResult.Failure -> _uiState.update { it.copy(isSearchingHsn = false) }
            }
        }
    }

    fun onPurchaseBarcodeScanned(rawCode: String) {
        val code = rawCode.trim()
        if (code.isEmpty()) return
        val draft = _uiState.value.purchaseInvoiceFormDraft ?: return
        if (draft.isSubmitting || draft.isRequestingApproval || draft.hasUnresolvedAttempt) return
        val branchId = draft.branchId ?: sessionVault.getSession()?.activeBranchId
        val gen = sessionVault.currentGeneration()

        _uiState.update { it.copy(isLookingUpBarcode = true) }
        viewModelScope.launch {
            val lookupRes = if (_uiState.value.isOnline) {
                barcodeRepository.lookupExternalBarcode(code)
            } else {
                AppResult.Failure(ApiError("offline", "Offline"))
            }
            if (gen != sessionVault.currentGeneration()) return@launch

            when (lookupRes) {
                is AppResult.Success -> {
                    val dto = lookupRes.value
                    _uiState.update { it.copy(isLookingUpBarcode = false) }
                    if (dto.source.equals("LOCAL", ignoreCase = true) && !dto.matchedProductId.isNullOrBlank()) {
                        upsertScannedLocalLine(
                            productId = dto.matchedProductId,
                            variantId = dto.matchedProductVariantId,
                            productName = dto.productName.orEmpty(),
                            variantName = dto.variantName,
                            purchasePrice = dto.purchasePrice ?: BigDecimal.ZERO,
                            hsnCode = dto.hsnCode.orEmpty(),
                            gstRate = dto.gstRate ?: BigDecimal.ZERO,
                            unit = dto.unitOfMeasure?.ifBlank { "pcs" } ?: "pcs",
                            barcode = dto.barcode ?: code,
                        )
                    } else if (dto.found == true && !dto.productName.isNullOrBlank()) {
                        // Never copy external MRP into purchaseRateText.
                        upsertScannedNewProductLine(
                            barcode = dto.barcode ?: code,
                            productName = dto.productName,
                            category = dto.category.orEmpty(),
                            hsnCode = dto.hsnCode.orEmpty(),
                            gstRate = dto.gstRate,
                            mrp = dto.mrp,
                            source = dto.source,
                            isVerified = dto.isVerified,
                            manufacturer = dto.manufacturer,
                            hsnSuggested = dto.hsnSuggested == true,
                            note = null,
                        )
                    } else {
                        upsertScannedNewProductLine(
                            barcode = dto.barcode ?: code,
                            productName = "",
                            category = "",
                            hsnCode = "",
                            gstRate = null,
                            mrp = null,
                            source = null,
                            isVerified = null,
                            manufacturer = null,
                            hsnSuggested = false,
                            note = dto.message?.takeIf { it.isNotBlank() } ?: "not_found",
                        )
                    }
                }
                is AppResult.Failure -> {
                    // Fall back to local Room barcode cache when offline or lookup endpoint fails.
                    val localRes = barcodeRepository.resolveBarcode(code, branchId, isOnline = false)
                    if (gen != sessionVault.currentGeneration()) return@launch
                    _uiState.update { it.copy(isLookingUpBarcode = false) }
                    val hit = (localRes as? AppResult.Success)?.value?.firstOrNull()
                    if (hit != null && !hit.productId.isNullOrBlank()) {
                        val cachedProd = _uiState.value.products.firstOrNull { it.id == hit.productId }
                        upsertScannedLocalLine(
                            productId = hit.productId,
                            variantId = hit.productVariantId,
                            productName = hit.productName.orEmpty(),
                            variantName = hit.variantName,
                            purchasePrice = cachedProd?.purchasePrice ?: BigDecimal.ZERO,
                            hsnCode = hit.hsnCode.orEmpty(),
                            gstRate = hit.gstRate ?: BigDecimal.ZERO,
                            unit = cachedProd?.unitOfMeasure ?: "pcs",
                            barcode = hit.matchedBarcode ?: code,
                        )
                    } else {
                        upsertScannedNewProductLine(
                            barcode = code,
                            productName = "",
                            category = "",
                            hsnCode = "",
                            gstRate = null,
                            mrp = null,
                            source = null,
                            isVerified = null,
                            manufacturer = null,
                            hsnSuggested = false,
                            note = "not_found",
                        )
                    }
                }
            }
        }
    }

    private fun upsertScannedLocalLine(
        productId: String,
        variantId: String?,
        productName: String,
        variantName: String?,
        purchasePrice: BigDecimal,
        hsnCode: String,
        gstRate: BigDecimal,
        unit: String,
        barcode: String,
    ) {
        updatePurchaseInvoiceDraft { draft ->
            val existingIdx = draft.lines.indexOfFirst {
                !it.isNewProduct && it.productId == productId && (it.productVariantId.orEmpty() == variantId.orEmpty())
            }
            if (existingIdx >= 0) {
                val updatedLines = draft.lines.mapIndexed { idx, line ->
                    if (idx == existingIdx) {
                        val curQty = com.muhaasib.app.core.uom.QuantityUtils.parseDecimal(line.qtyText) ?: BigDecimal.ZERO
                        line.copy(qtyText = curQty.add(BigDecimal.ONE).stripTrailingZeros().toPlainString())
                    } else {
                        line
                    }
                }
                return@updatePurchaseInvoiceDraft draft.copy(lines = updatedLines)
            }
            val newLine = PurchaseInvoiceLineDraft(
                productId = productId,
                productName = productName,
                productVariantId = variantId,
                variantName = variantName,
                qtyText = "1",
                unit = unit,
                purchaseRateText = purchasePrice.stripTrailingZeros().toPlainString(),
                hsnCode = hsnCode,
                gstRateText = gstRate.stripTrailingZeros().toPlainString(),
                barcode = barcode,
            )
            val nextLines = if (draft.lines.size == 1 && draft.lines.first().isBlankPlaceholder) {
                listOf(newLine)
            } else {
                draft.lines + newLine
            }
            draft.copy(lines = nextLines)
        }
    }

    private fun upsertScannedNewProductLine(
        barcode: String,
        productName: String,
        category: String,
        hsnCode: String,
        gstRate: BigDecimal?,
        mrp: BigDecimal?,
        source: String?,
        isVerified: Boolean?,
        manufacturer: String?,
        hsnSuggested: Boolean,
        note: String?,
    ) {
        val normalized = barcode.trim().uppercase()
        updatePurchaseInvoiceDraft { draft ->
            val existingIdx = draft.lines.indexOfFirst {
                it.isNewProduct && it.barcode.trim().uppercase() == normalized
            }
            if (existingIdx >= 0) {
                val updatedLines = draft.lines.mapIndexed { idx, line ->
                    if (idx == existingIdx) {
                        val curQty = com.muhaasib.app.core.uom.QuantityUtils.parseDecimal(line.qtyText) ?: BigDecimal.ZERO
                        line.copy(qtyText = curQty.add(BigDecimal.ONE).stripTrailingZeros().toPlainString())
                    } else {
                        line
                    }
                }
                return@updatePurchaseInvoiceDraft draft.copy(lines = updatedLines)
            }
            val newLine = PurchaseInvoiceLineDraft(
                isNewProduct = true,
                newProductName = productName,
                newProductCategory = category,
                qtyText = "1",
                unit = "pcs",
                purchaseRateText = "",
                mrpText = mrp?.stripTrailingZeros()?.toPlainString().orEmpty(),
                hsnCode = hsnCode,
                gstRateText = gstRate?.stripTrailingZeros()?.toPlainString() ?: "0",
                barcode = barcode.trim(),
                lookupSource = source,
                lookupVerified = isVerified,
                lookupManufacturer = manufacturer,
                hsnSuggested = hsnSuggested,
                lookupNote = note,
            )
            val nextLines = if (draft.lines.size == 1 && draft.lines.first().isBlankPlaceholder) {
                listOf(newLine)
            } else {
                draft.lines + newLine
            }
            draft.copy(lines = nextLines)
        }
    }

    fun setPurchaseInvoiceDraftAttachment(
        fileName: String,
        contentType: String,
        bytes: ByteArray,
        expectedDraftKey: String? = _uiState.value.purchaseInvoiceFormDraft?.idempotencyKey,
    ) {
        val error = ExpenseAttachmentValidator.validate(bytes, contentType)
        _uiState.update { cur ->
            val draft = cur.purchaseInvoiceFormDraft ?: return@update cur
            if (expectedDraftKey != null && draft.idempotencyKey != expectedDraftKey) {
                return@update cur.copy(
                    actionError = ApiError(
                        code = "attachment_target_changed",
                        message = "The purchase invoice draft changed before the file was read.",
                    ),
                )
            }
            if (draft.isSubmitting || draft.isRequestingApproval || draft.hasUnresolvedAttempt) return@update cur
            if (error != null) {
                cur.copy(purchaseInvoiceFormDraft = draft.copy(error = error))
            } else {
                val upload = PendingAttachmentUpload(
                    fileName = fileName,
                    contentType = contentType.trim().lowercase(),
                    bytes = bytes,
                    branchId = draft.branchId ?: cur.activeBranchId,
                )
                cur.copy(purchaseInvoiceFormDraft = draft.copy(attachment = upload, error = null))
            }
        }
    }

    fun dismissPurchaseInvoiceDialog() {
        _uiState.update { cur ->
            val draft = cur.purchaseInvoiceFormDraft ?: return@update cur
            if (draft.isSubmitting || draft.isRequestingApproval) return@update cur
            cur.copy(
                purchaseInvoiceFormDraft = null,
                unresolvedPurchaseInvoiceDraft = if (draft.hasUnresolvedAttempt) draft else null,
            )
        }
    }

    fun discardPurchaseInvoiceRetryAttempt() {
        _uiState.update { cur ->
            val draft = cur.purchaseInvoiceFormDraft ?: return@update cur
            if (draft.isSubmitting || draft.isRequestingApproval) return@update cur
            cur.copy(
                purchaseInvoiceFormDraft = draft.copy(
                    idempotencyKey = UUID.randomUUID().toString(),
                    hasUnresolvedAttempt = false,
                    branchId = cur.activeBranchId,
                    error = null,
                ),
                unresolvedPurchaseInvoiceDraft = null,
            )
        }
    }

    fun submitPurchaseInvoice() {
        val draft = _uiState.value.purchaseInvoiceFormDraft ?: return
        if (draft.isSubmitting || draft.isRequestingApproval) return
        if (!_uiState.value.isOnline) {
            _uiState.update {
                it.copy(
                    purchaseInvoiceFormDraft = draft.copy(
                        error = ApiError(
                            code = "offline_not_allowed",
                            message = "Internet connection is required to record purchase invoices.",
                        ),
                    ),
                )
            }
            return
        }
        val (gen, session) = sessionVault.snapshotWithGeneration()
        if (session == null) return
        val branchId = draft.branchId ?: session.activeBranchId
        if (branchId.isNullOrBlank()) {
            _uiState.update {
                it.copy(
                    purchaseInvoiceFormDraft = draft.copy(
                        error = ApiError(code = "branch_required", message = "Select an active shop/godown first."),
                    ),
                )
            }
            return
        }

        val validationError = validatePurchaseInvoiceDraft(draft, session.isOwner)
        if (validationError != null) {
            _uiState.update { it.copy(purchaseInvoiceFormDraft = draft.copy(error = validationError)) }
            return
        }

        val freight = parseBoundedNonNegativeMoney(draft.freightText.ifBlank { "0" })!!
        val discount = parseBoundedNonNegativeMoney(draft.purchaseDiscountText.ifBlank { "0" })!!
        val tax = parseBoundedNonNegativeMoney(draft.nonCreditableTaxText.ifBlank { "0" })!!
        val other = parseSignedMoney(draft.otherAdjustmentsText.ifBlank { "0" })!!
        val printedBill = draft.printedBillTotalText.trim().takeIf { it.isNotEmpty() }?.let {
            parseBoundedNonNegativeMoney(it)!!
        }
        val amountPaid = parseBoundedNonNegativeMoney(draft.amountPaidText.ifBlank { "0" })!!
        val purchaseDate = draft.purchaseDate.trim().ifEmpty { todayDateString() }
        val effectiveMode = if (amountPaid > BigDecimal.ZERO) draft.paymentMode else SupplierPaymentModes.CREDIT
        val linkedSupplier = draft.supplierId?.trim()?.takeIf { it.isNotEmpty() }

        val lineInputs = draft.lines.map { line ->
            val imeis = parseImeiList(line.imeisText)
            val qty = com.muhaasib.app.core.uom.QuantityUtils.parseDecimal(line.qtyText)!!
            val rate = parseBoundedNonNegativeMoney(line.purchaseRateText)!!
            val lineDisc = parseBoundedNonNegativeMoney(line.lineDiscountText.ifBlank { "0" })!!
            val gst = parseBoundedNonNegativeMoney(line.gstRateText.ifBlank { "0" })!!
            val hsn = line.hsnCode.trim().takeIf { it.isNotEmpty() }
            val unit = line.unit.trim().takeIf { it.isNotEmpty() }
            if (line.isNewProduct) {
                val sellPrice = line.sellPriceText.trim().takeIf { it.isNotEmpty() }?.let {
                    parseBoundedNonNegativeMoney(it)!!
                } ?: BigDecimal.ZERO
                val mrp = line.mrpText.trim().takeIf { it.isNotEmpty() }?.let {
                    parseBoundedNonNegativeMoney(it)!!
                }
                val exchangePrice = line.exchangePriceText.trim().takeIf { it.isNotEmpty() }?.let {
                    parseBoundedNonNegativeMoney(it)!!
                }
                PurchaseInvoiceLineInput(
                    productId = null,
                    qty = qty,
                    purchaseRate = rate,
                    lineDiscount = lineDisc,
                    hsnCode = hsn,
                    gstRate = gst,
                    isTaxCreditable = line.isTaxCreditable,
                    imeis = imeis.takeIf { it.isNotEmpty() },
                    unit = unit,
                    newProduct = ReviewedInvoiceLineInputNewProduct(
                        name = line.newProductName.trim(),
                        category = line.newProductCategory.trim().takeIf { it.isNotEmpty() },
                        sellPrice = sellPrice,
                        mrp = mrp,
                        exchangePrice = exchangePrice,
                        gstRate = gst,
                        isTaxable = gst > BigDecimal.ZERO,
                        hsnCode = hsn,
                        barcode = line.barcode.trim().takeIf { it.isNotEmpty() },
                        unitOfMeasure = unit,
                        allowDecimalQty = qty.stripTrailingZeros().scale() > 0,
                        isSerialized = imeis.isNotEmpty(),
                    ),
                )
            } else {
                PurchaseInvoiceLineInput(
                    productId = line.productId.trim(),
                    qty = qty,
                    purchaseRate = rate,
                    productVariantId = line.productVariantId?.trim()?.takeIf { it.isNotEmpty() },
                    lineDiscount = lineDisc,
                    hsnCode = hsn,
                    gstRate = gst,
                    isTaxCreditable = line.isTaxCreditable,
                    imeis = imeis.takeIf { it.isNotEmpty() },
                    unit = unit,
                )
            }
        }

        val command = CreatePurchaseInvoiceCommand(
            purchaseDate = purchaseDate,
            lines = lineInputs,
            supplierId = linkedSupplier,
            supplierName = draft.supplierName.trim().takeIf { it.isNotEmpty() },
            supplierPhone = draft.supplierPhone.trim().takeIf { it.isNotEmpty() },
            supplierAddress = draft.supplierAddress.trim().takeIf { it.isNotEmpty() },
            supplierInvoiceNo = draft.supplierInvoiceNo.trim().takeIf { it.isNotEmpty() },
            documentClassification = draft.documentClassification,
            freight = freight,
            purchaseDiscount = discount,
            nonCreditableTax = tax,
            otherAdjustments = other,
            printedBillTotal = printedBill,
            amountPaid = amountPaid,
            paymentMode = effectiveMode,
            paymentAccountId = if (amountPaid > BigDecimal.ZERO) draft.paymentAccountId else null,
            supplierPaymentApprovalRequestId = if (amountPaid > BigDecimal.ZERO) draft.approvalRequestId else null,
            duplicateOverrideReason = if (session.isOwner) {
                draft.duplicateOverrideReason.trim().takeIf { it.isNotEmpty() }
            } else {
                null
            },
        )

        val frozenDraft = draft.copy(
            branchId = branchId,
            attachment = draft.attachment?.copy(branchId = draft.attachment.branchId ?: branchId),
            isSubmitting = true,
            error = null,
        )
        _uiState.update { it.copy(purchaseInvoiceFormDraft = frozenDraft) }
        viewModelScope.launch {
            val createRes = repository.createPurchaseInvoice(
                branchId = branchId,
                command = command,
                idempotencyKey = frozenDraft.idempotencyKey,
                expectedGeneration = gen,
            )
            if (gen != sessionVault.currentGeneration()) return@launch
            when (createRes) {
                is AppResult.Failure -> {
                    val code = createRes.error.code
                    val needsApproval = code == "supplier_payment_approval_required"
                    val isDup = code == "duplicate_supplier_invoice" || code == "duplicate_override_reason_required"
                    val rotateKey = isDup || needsApproval || createRes.error.isDefinitivePreCommitRejection()
                    val updatedDraft = frozenDraft.copy(
                        isSubmitting = false,
                        needsOwnerApproval = needsApproval || frozenDraft.needsOwnerApproval,
                        duplicateDetected = isDup || frozenDraft.duplicateDetected,
                        hasUnresolvedAttempt = !rotateKey,
                        idempotencyKey = if (rotateKey) UUID.randomUUID().toString() else frozenDraft.idempotencyKey,
                        error = createRes.error,
                    )
                    _uiState.update { cur ->
                        cur.copy(
                            purchaseInvoiceFormDraft = updatedDraft,
                            unresolvedPurchaseInvoiceDraft = if (updatedDraft.hasUnresolvedAttempt) updatedDraft else null,
                        )
                    }
                }
                is AppResult.Success -> {
                    val createdId = createRes.value.id
                    val pendingAttachment = frozenDraft.attachment?.copy(branchId = branchId)
                    _uiState.update {
                        it.copy(purchaseInvoiceFormDraft = null, unresolvedPurchaseInvoiceDraft = null)
                    }
                    catalogueRepository.syncBranchInventory(branchId)
                    catalogueRepository.syncProducts()
                    barcodeRepository.syncAllBarcodes(branchId)
                    refreshReferenceData()
                    loadPurchaseInvoices(page = 1, append = false)
                    loadPurchases(page = 1, append = false)

                    if (pendingAttachment != null) {
                        val uploadRes = repository.uploadPurchaseInvoiceAttachment(
                            invoiceId = createdId,
                            fileName = pendingAttachment.fileName,
                            contentType = pendingAttachment.contentType,
                            bytes = pendingAttachment.bytes,
                            branchId = pendingAttachment.branchId,
                            idempotencyKey = pendingAttachment.idempotencyKey,
                            expectedGeneration = gen,
                        )
                        if (gen != sessionVault.currentGeneration()) return@launch
                        when (uploadRes) {
                            is AppResult.Success -> _events.tryEmit(SupplierEvent.PURCHASE_RECORDED)
                            is AppResult.Failure -> {
                                _events.tryEmit(SupplierEvent.PURCHASE_RECORDED_ATTACHMENT_FAILED)
                                _uiState.update { cur ->
                                    cur.copy(
                                        failedPurchaseInvoiceAttachments = cur.failedPurchaseInvoiceAttachments + (createdId to pendingAttachment),
                                        failedPurchaseInvoiceAttachment = if (cur.selectedPurchaseInvoice?.id == createdId) {
                                            pendingAttachment
                                        } else {
                                            cur.failedPurchaseInvoiceAttachment
                                        },
                                        actionError = uploadRes.error,
                                    )
                                }
                            }
                        }
                    } else {
                        _events.tryEmit(SupplierEvent.PURCHASE_RECORDED)
                    }
                }
            }
        }
    }

    fun requestApprovalForPurchaseInvoiceDraft() {
        val draft = _uiState.value.purchaseInvoiceFormDraft ?: return
        if (draft.isRequestingApproval || draft.isSubmitting) return
        val amountPaid = parsePositivePaymentAmount(draft.amountPaidText) ?: run {
            _uiState.update {
                it.copy(
                    purchaseInvoiceFormDraft = draft.copy(
                        error = ApiError(code = "invalid_amount", message = "Enter a positive upfront amount paid first."),
                    ),
                )
            }
            return
        }
        val (gen, session) = sessionVault.snapshotWithGeneration()
        if (session == null) return
        _uiState.update { it.copy(purchaseInvoiceFormDraft = draft.copy(isRequestingApproval = true, error = null)) }
        viewModelScope.launch {
            val res = repository.requestSupplierPaymentApproval(
                amount = amountPaid,
                supplierId = draft.supplierId,
                branchId = draft.branchId ?: session.activeBranchId,
                reason = draft.approvalReason.ifBlank { "Upfront payment for purchase invoice ${draft.supplierInvoiceNo}" },
                metadata = SupplierPaymentApprovalMetadata(
                    supplierId = draft.supplierId,
                    supplierName = draft.supplierName.ifBlank { null },
                    paymentMode = draft.paymentMode,
                    paymentAccountId = draft.paymentAccountId,
                    referenceNo = draft.supplierInvoiceNo.ifBlank { null },
                    source = "purchase_invoice",
                ),
                expectedGeneration = gen,
            )
            if (gen != sessionVault.currentGeneration()) return@launch
            when (res) {
                is AppResult.Success -> {
                    _uiState.update {
                        it.copy(
                            purchaseInvoiceFormDraft = draft.copy(
                                isRequestingApproval = false,
                                needsOwnerApproval = true,
                                error = null,
                            ),
                        )
                    }
                    _events.tryEmit(SupplierEvent.APPROVAL_REQUESTED)
                    refreshReferenceData()
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(purchaseInvoiceFormDraft = draft.copy(isRequestingApproval = false, error = res.error))
                }
            }
        }
    }

    private fun validatePurchaseInvoiceDraft(draft: PurchaseInvoiceFormDraft, isOwner: Boolean): ApiError? {
        if (draft.lines.isEmpty()) {
            return ApiError(code = "purchase_lines_required", message = "Add at least one item line.")
        }
        val seenImeis = mutableSetOf<String>()
        draft.lines.forEachIndexed { idx, line ->
            val label = "Line ${idx + 1}"
            if (line.isNewProduct) {
                if (line.newProductName.trim().isEmpty()) {
                    return ApiError(code = "invalid_inline_product", message = "$label: Enter a product name.")
                }
                if (line.sellPriceText.trim().isNotEmpty() && parseBoundedNonNegativeMoney(line.sellPriceText) == null) {
                    return ApiError(code = "invalid_inline_product", message = "$label: Enter a valid non-negative sell price.")
                }
                if (line.mrpText.trim().isNotEmpty() && parseBoundedNonNegativeMoney(line.mrpText) == null) {
                    return ApiError(code = "invalid_mrp", message = "$label: Enter a valid non-negative MRP.")
                }
                if (line.exchangePriceText.trim().isNotEmpty() && parseBoundedNonNegativeMoney(line.exchangePriceText) == null) {
                    return ApiError(code = "invalid_exchange_price", message = "$label: Enter a valid non-negative exchange price.")
                }
                if (line.barcode.trim().length > 64) {
                    return ApiError(code = "barcode_lookup_invalid", message = "$label: Barcode cannot exceed 64 characters.")
                }
            } else if (line.productId.isBlank()) {
                return ApiError(code = "product_required", message = "$label: Select a product or toggle New product.")
            }
            val qty = com.muhaasib.app.core.uom.QuantityUtils.parseDecimal(line.qtyText)
                ?: return ApiError(code = "invalid_qty", message = "$label: Quantity must be greater than zero (up to 3 decimals).")
            val rate = parseBoundedNonNegativeMoney(line.purchaseRateText)
                ?: return ApiError(code = "invalid_rate", message = "$label: Enter a valid non-negative purchase rate.")
            val lineDisc = parseBoundedNonNegativeMoney(line.lineDiscountText.ifBlank { "0" })
                ?: return ApiError(code = "invalid_line_discount", message = "$label: Enter a valid non-negative line discount.")
            val lineGross = rate.multiply(qty).setScale(2, RoundingMode.HALF_UP)
            if (lineDisc > lineGross) {
                return ApiError(code = "discount_exceeds_line_total", message = "$label: Discount cannot exceed line amount.")
            }
            val gst = parseBoundedNonNegativeMoney(line.gstRateText.ifBlank { "0" })
                ?: return ApiError(code = "invalid_gst_rate", message = "$label: Enter a valid GST rate (0–100).")
            if (gst > BigDecimal(100)) {
                return ApiError(code = "invalid_gst_rate", message = "$label: GST rate must be between 0 and 100.")
            }
            if (line.hsnCode.trim().length > 32) {
                return ApiError(code = "invalid_hsn_code", message = "$label: HSN code cannot exceed 32 characters.")
            }
            val imeis = parseImeiList(line.imeisText)
            if (imeis.isNotEmpty()) {
                if (BigDecimal.valueOf(imeis.size.toLong()).compareTo(qty) != 0) {
                    return ApiError(code = "imei_count_mismatch", message = "$label: IMEI count (${imeis.size}) must match quantity ($qty).")
                }
                imeis.forEach { imei ->
                    if (!seenImeis.add(imei.lowercase())) {
                        return ApiError(code = "duplicate_imei", message = "$label: Duplicate IMEI '$imei' in invoice.")
                    }
                }
            }
        }
        val freight = parseBoundedNonNegativeMoney(draft.freightText.ifBlank { "0" })
            ?: return ApiError(code = "invalid_freight", message = "Enter a valid non-negative freight amount.")
        val discount = parseBoundedNonNegativeMoney(draft.purchaseDiscountText.ifBlank { "0" })
            ?: return ApiError(code = "invalid_discount", message = "Enter a valid non-negative discount amount.")
        val tax = parseBoundedNonNegativeMoney(draft.nonCreditableTaxText.ifBlank { "0" })
            ?: return ApiError(code = "invalid_tax", message = "Enter a valid non-negative non-creditable tax amount.")
        parseSignedMoney(draft.otherAdjustmentsText.ifBlank { "0" })
            ?: return ApiError(code = "invalid_adjustment", message = "Enter a valid adjustment amount.")
        if (draft.printedBillTotalText.trim().isNotEmpty()) {
            parseBoundedNonNegativeMoney(draft.printedBillTotalText)
                ?: return ApiError(code = "invalid_printed_bill_total", message = "Enter a valid non-negative printed bill total.")
        }
        val paid = parseBoundedNonNegativeMoney(draft.amountPaidText.ifBlank { "0" })
            ?: return ApiError(code = "invalid_payment_amount", message = "Enter a valid non-negative amount paid.")

        val preview = draft.preview
            ?: return ApiError(code = "invalid_landed_cost", message = "Total landed cost cannot be negative on any line.")
        if (freight < BigDecimal.ZERO || discount < BigDecimal.ZERO || tax < BigDecimal.ZERO) {
            return ApiError(code = "invalid_landed_cost", message = "Landed cost inputs cannot be negative.")
        }
        if (paid > preview.totalAmount) {
            return ApiError(code = "payment_exceeds_total", message = "Amount paid cannot exceed invoice grand total.")
        }
        if (paid > BigDecimal.ZERO && draft.paymentMode !in SupplierPaymentModes.paidModes) {
            return ApiError(code = "invalid_payment_mode", message = "Select a valid non-Credit payment mode for upfront payment.")
        }
        val date = draft.purchaseDate.trim().ifEmpty { todayDateString() }
        if (!isValidIsoDate(date)) {
            return ApiError(code = "invalid_date", message = "Enter purchase date in YYYY-MM-DD format.")
        }
        if (draft.documentClassification == PurchaseDocumentClassifications.INVOICED && draft.supplierInvoiceNo.trim().isEmpty()) {
            return ApiError(
                code = "supplier_invoice_no_required",
                message = "Supplier invoice number is required for INVOICED purchases.",
            )
        }
        if (draft.duplicateDetected && isOwner && draft.duplicateOverrideReason.trim().isEmpty()) {
            return ApiError(
                code = "duplicate_override_reason_required",
                message = "Provide a duplicate override reason to save as owner.",
            )
        }
        return null
    }

    fun openPurchaseInvoiceDetail(summary: PurchaseInvoiceSummaryItemDto) {
        val (gen, session) = sessionVault.snapshotWithGeneration()
        if (session == null) return
        val reqId = ++purchaseInvoiceAttachmentsRequestSeq
        _uiState.update { cur ->
            val pendingRetry = cur.failedPurchaseInvoiceAttachments[summary.id]
            cur.copy(
                selectedPurchaseInvoice = null,
                selectedPurchaseInvoiceAttachments = emptyList(),
                isLoadingPurchaseInvoiceAttachments = true,
                failedPurchaseInvoiceAttachment = pendingRetry,
                purchaseInvoiceDetailError = if (pendingRetry != null) {
                    ApiError(
                        code = "attachment_upload_pending_retry",
                        message = "Previous invoice upload (${pendingRetry.fileName}) failed. Tap Retry to upload it.",
                    )
                } else {
                    null
                },
            )
        }
        viewModelScope.launch {
            val detailRes = repository.getPurchaseInvoiceById(summary.id, expectedGeneration = gen)
            val attRes = repository.listPurchaseInvoiceAttachments(summary.id, expectedGeneration = gen)
            if (gen != sessionVault.currentGeneration() || reqId != purchaseInvoiceAttachmentsRequestSeq) return@launch
            when (detailRes) {
                is AppResult.Success -> _uiState.update {
                    it.copy(
                        selectedPurchaseInvoice = detailRes.value,
                        selectedPurchaseInvoiceAttachments = if (attRes is AppResult.Success) attRes.value else emptyList(),
                        isLoadingPurchaseInvoiceAttachments = false,
                    )
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(
                        isLoadingPurchaseInvoiceAttachments = false,
                        purchaseInvoiceDetailError = detailRes.error,
                    )
                }
            }
        }
    }

    fun closePurchaseInvoiceDetail() {
        purchaseInvoiceAttachmentsRequestSeq++
        _uiState.update {
            it.copy(
                selectedPurchaseInvoice = null,
                selectedPurchaseInvoiceAttachments = emptyList(),
                failedPurchaseInvoiceAttachment = null,
                purchaseInvoiceDetailError = null,
            )
        }
    }

    fun uploadDetailInvoiceAttachment(
        invoiceId: String,
        fileName: String,
        contentType: String,
        bytes: ByteArray,
    ) {
        val current = _uiState.value
        val error = ExpenseAttachmentValidator.validate(bytes, contentType)
        if (error != null) {
            _uiState.update { cur ->
                if (cur.selectedPurchaseInvoice?.id == invoiceId) {
                    cur.copy(purchaseInvoiceDetailError = error)
                } else {
                    cur.copy(actionError = error)
                }
            }
            return
        }
        val branchId = current.selectedPurchaseInvoice?.takeIf { it.id == invoiceId }?.branchId ?: current.activeBranchId
        executeDetailInvoiceAttachmentUpload(
            invoiceId,
            PendingAttachmentUpload(
                fileName = fileName,
                contentType = contentType.trim().lowercase(),
                bytes = bytes,
                branchId = branchId,
            ),
        )
    }

    fun retryDetailInvoiceAttachment() {
        val invoice = _uiState.value.selectedPurchaseInvoice ?: return
        val pending = _uiState.value.failedPurchaseInvoiceAttachments[invoice.id]
            ?: _uiState.value.failedPurchaseInvoiceAttachment
            ?: return
        executeDetailInvoiceAttachmentUpload(invoice.id, pending)
    }

    private fun executeDetailInvoiceAttachmentUpload(invoiceId: String, upload: PendingAttachmentUpload) {
        if (_uiState.value.isUploadingPurchaseInvoiceAttachment) return
        val (gen, session) = sessionVault.snapshotWithGeneration()
        if (session == null) return
        val pinnedBranch = upload.branchId ?: session.activeBranchId
        val pinnedUpload = upload.copy(branchId = pinnedBranch)
        _uiState.update { it.copy(isUploadingPurchaseInvoiceAttachment = true, purchaseInvoiceDetailError = null) }
        viewModelScope.launch {
            val res = repository.uploadPurchaseInvoiceAttachment(
                invoiceId = invoiceId,
                fileName = pinnedUpload.fileName,
                contentType = pinnedUpload.contentType,
                bytes = pinnedUpload.bytes,
                branchId = pinnedBranch,
                idempotencyKey = pinnedUpload.idempotencyKey,
                expectedGeneration = gen,
            )
            if (gen != sessionVault.currentGeneration()) return@launch
            when (res) {
                is AppResult.Success -> {
                    _events.tryEmit(SupplierEvent.ATTACHMENT_UPLOADED)
                    val isSameInvoiceNow = _uiState.value.selectedPurchaseInvoice?.id == invoiceId
                    if (isSameInvoiceNow) purchaseInvoiceAttachmentsRequestSeq++
                    _uiState.update { cur ->
                        val isSameInvoice = cur.selectedPurchaseInvoice?.id == invoiceId
                        cur.copy(
                            isUploadingPurchaseInvoiceAttachment = false,
                            isLoadingPurchaseInvoiceAttachments = if (isSameInvoice) false else cur.isLoadingPurchaseInvoiceAttachments,
                            failedPurchaseInvoiceAttachments = cur.failedPurchaseInvoiceAttachments - invoiceId,
                            failedPurchaseInvoiceAttachment = if (isSameInvoice) null else cur.failedPurchaseInvoiceAttachment,
                            selectedPurchaseInvoiceAttachments = if (isSameInvoice) {
                                (cur.selectedPurchaseInvoiceAttachments + res.value).distinctBy { it.id }
                            } else {
                                cur.selectedPurchaseInvoiceAttachments
                            },
                        )
                    }
                }
                is AppResult.Failure -> _uiState.update { cur ->
                    val isSameInvoice = cur.selectedPurchaseInvoice?.id == invoiceId
                    cur.copy(
                        isUploadingPurchaseInvoiceAttachment = false,
                        failedPurchaseInvoiceAttachments = cur.failedPurchaseInvoiceAttachments + (invoiceId to pinnedUpload),
                        failedPurchaseInvoiceAttachment = if (isSameInvoice) pinnedUpload else cur.failedPurchaseInvoiceAttachment,
                        purchaseInvoiceDetailError = if (isSameInvoice) res.error else cur.purchaseInvoiceDetailError,
                    )
                }
            }
        }
    }

    fun openReclassifyInvoiceDialog(invoice: PurchaseInvoiceDetailDto) {
        _uiState.update { cur ->
            val restored = cur.unresolvedReclassifiesByInvoice[invoice.id]
            cur.copy(
                reclassifyInvoiceDraft = restored ?: ReclassifyPurchaseInvoiceDraft(
                    invoice = invoice,
                    supplierInvoiceNo = invoice.supplierInvoiceNo.orEmpty(),
                    branchId = invoice.branchId ?: cur.activeBranchId,
                ),
            )
        }
    }

    fun updateReclassifyInvoiceDraft(transform: (ReclassifyPurchaseInvoiceDraft) -> ReclassifyPurchaseInvoiceDraft) {
        _uiState.update { cur ->
            val draft = cur.reclassifyInvoiceDraft ?: return@update cur
            if (draft.isSubmitting || draft.hasUnresolvedAttempt) return@update cur
            cur.copy(reclassifyInvoiceDraft = transform(draft).copy(error = null))
        }
    }

    fun dismissReclassifyInvoiceDialog() {
        _uiState.update { cur ->
            val draft = cur.reclassifyInvoiceDraft ?: return@update cur
            if (draft.isSubmitting) return@update cur
            val nextUnresolved = if (draft.hasUnresolvedAttempt) {
                cur.unresolvedReclassifiesByInvoice + (draft.invoice.id to draft)
            } else {
                cur.unresolvedReclassifiesByInvoice - draft.invoice.id
            }
            cur.copy(reclassifyInvoiceDraft = null, unresolvedReclassifiesByInvoice = nextUnresolved)
        }
    }

    fun discardReclassifyInvoiceRetryAttempt() {
        _uiState.update { cur ->
            val draft = cur.reclassifyInvoiceDraft ?: return@update cur
            if (draft.isSubmitting) return@update cur
            cur.copy(
                reclassifyInvoiceDraft = draft.copy(
                    idempotencyKey = UUID.randomUUID().toString(),
                    hasUnresolvedAttempt = false,
                    error = null,
                ),
                unresolvedReclassifiesByInvoice = cur.unresolvedReclassifiesByInvoice - draft.invoice.id,
            )
        }
    }

    fun submitReclassifyInvoice() {
        val draft = _uiState.value.reclassifyInvoiceDraft ?: return
        if (draft.isSubmitting) return
        if (draft.supplierInvoiceNo.trim().isEmpty()) {
            _uiState.update {
                it.copy(
                    reclassifyInvoiceDraft = draft.copy(
                        error = ApiError("supplier_invoice_no_required", "Supplier invoice number is required."),
                    ),
                )
            }
            return
        }
        if (draft.reason.trim().isEmpty()) {
            _uiState.update {
                it.copy(
                    reclassifyInvoiceDraft = draft.copy(
                        error = ApiError("reclassification_reason_required", "Reason is required to reclassify to INVOICED."),
                    ),
                )
            }
            return
        }
        val (gen, session) = sessionVault.snapshotWithGeneration()
        if (session == null) return
        if (draft.duplicateDetected && session.isOwner && draft.duplicateOverrideReason.trim().isEmpty()) {
            _uiState.update {
                it.copy(
                    reclassifyInvoiceDraft = draft.copy(
                        error = ApiError("duplicate_override_reason_required", "Enter a duplicate override reason."),
                    ),
                )
            }
            return
        }
        val pinnedBranch = draft.branchId ?: draft.invoice.branchId ?: session.activeBranchId
        val frozenDraft = draft.copy(branchId = pinnedBranch, isSubmitting = true, error = null)
        _uiState.update { it.copy(reclassifyInvoiceDraft = frozenDraft) }
        viewModelScope.launch {
            val res = repository.reclassifyPurchaseInvoice(
                invoiceId = frozenDraft.invoice.id,
                supplierInvoiceNo = frozenDraft.supplierInvoiceNo,
                reason = frozenDraft.reason,
                expectedRowVersion = frozenDraft.invoice.toExpectedRowVersionIntOrNull(),
                duplicateOverrideReason = if (session.isOwner) {
                    frozenDraft.duplicateOverrideReason.trim().takeIf { it.isNotEmpty() }
                } else {
                    null
                },
                branchId = pinnedBranch,
                idempotencyKey = frozenDraft.idempotencyKey,
                expectedGeneration = gen,
            )
            if (gen != sessionVault.currentGeneration()) return@launch
            when (res) {
                is AppResult.Success -> {
                    _uiState.update { cur ->
                        cur.copy(
                            reclassifyInvoiceDraft = null,
                            unresolvedReclassifiesByInvoice = cur.unresolvedReclassifiesByInvoice - frozenDraft.invoice.id,
                            selectedPurchaseInvoice = if (cur.selectedPurchaseInvoice?.id == frozenDraft.invoice.id) {
                                res.value
                            } else {
                                cur.selectedPurchaseInvoice
                            },
                        )
                    }
                    _events.tryEmit(SupplierEvent.PURCHASE_RECLASSIFIED)
                    loadPurchaseInvoices(page = 1, append = false)
                }
                is AppResult.Failure -> {
                    val isStale = res.error.code == "purchase_stale_state"
                    val isDup = res.error.code == "duplicate_supplier_invoice" || res.error.code == "duplicate_override_reason_required"
                    val rotateKey = isStale || isDup || res.error.isDefinitivePreCommitRejection()
                    var refreshedInvoice = frozenDraft.invoice
                    if (isStale) {
                        val latest = repository.getPurchaseInvoiceById(frozenDraft.invoice.id, expectedGeneration = gen)
                        if (gen != sessionVault.currentGeneration()) return@launch
                        if (latest is AppResult.Success) {
                            refreshedInvoice = latest.value
                        }
                    }
                    val updatedDraft = frozenDraft.copy(
                        invoice = refreshedInvoice,
                        isSubmitting = false,
                        duplicateDetected = isDup || frozenDraft.duplicateDetected,
                        hasUnresolvedAttempt = !rotateKey,
                        idempotencyKey = if (rotateKey) UUID.randomUUID().toString() else frozenDraft.idempotencyKey,
                        error = res.error,
                    )
                    _uiState.update { cur ->
                        cur.copy(
                            reclassifyInvoiceDraft = updatedDraft,
                            selectedPurchaseInvoice = if (cur.selectedPurchaseInvoice?.id == refreshedInvoice.id) {
                                refreshedInvoice
                            } else {
                                cur.selectedPurchaseInvoice
                            },
                            unresolvedReclassifiesByInvoice = if (updatedDraft.hasUnresolvedAttempt) {
                                cur.unresolvedReclassifiesByInvoice + (refreshedInvoice.id to updatedDraft)
                            } else {
                                cur.unresolvedReclassifiesByInvoice - refreshedInvoice.id
                            },
                        )
                    }
                }
            }
        }
    }

    fun loadPurchases(page: Int = 1, append: Boolean = false) {
        val (gen, session) = sessionVault.snapshotWithGeneration()
        if (session == null) return
        val reqId = ++purchasesRequestSeq
        val st = _uiState.value
        val queryKey = st.currentPurchasesQueryKey()
        val isNewQuery = !append && st.loadedPurchasesQueryKey != queryKey
        val branchFilter = if (st.purchaseBranchScoped) session.activeBranchId else null
        _uiState.update { cur ->
            cur.copy(
                purchases = if (isNewQuery) emptyList() else cur.purchases,
                purchasesTotalCount = if (isNewQuery) 0 else cur.purchasesTotalCount,
                purchasesPage = if (isNewQuery) 1 else cur.purchasesPage,
                loadedPurchasesQueryKey = if (isNewQuery) queryKey else cur.loadedPurchasesQueryKey,
                isLoadingPurchases = true,
                purchasesError = null,
            )
        }
        viewModelScope.launch {
            val res = repository.listPurchases(
                branchId = branchFilter,
                documentClassification = st.purchaseClassificationFilter.apiValue,
                page = page,
                expectedGeneration = gen,
            )
            if (gen != sessionVault.currentGeneration() || reqId != purchasesRequestSeq) return@launch
            when (res) {
                is AppResult.Success -> _uiState.update { cur ->
                    val merged = if (append) {
                        (cur.purchases + res.value.items).distinctBy { it.id }
                    } else {
                        res.value.items
                    }
                    cur.copy(
                        purchases = merged,
                        purchasesTotalCount = res.value.totalCount,
                        purchasesPage = res.value.page,
                        loadedPurchasesQueryKey = queryKey,
                        isLoadingPurchases = false,
                        purchasesError = null,
                    )
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(isLoadingPurchases = false, purchasesError = res.error)
                }
            }
        }
    }

    fun loadMorePurchases() {
        val st = _uiState.value
        if (st.isLoadingPurchases || !st.purchasesHasMore) return
        loadPurchases(page = st.purchasesPage + 1, append = true)
    }

    fun openNewPurchaseDialog() {
        refreshReferenceData()
        val unresolved = _uiState.value.unresolvedPurchaseDraft
        if (unresolved != null) {
            _uiState.update { it.copy(purchaseFormDraft = unresolved) }
            return
        }
        if (_uiState.value.products.isEmpty()) {
            syncProductsForPicker()
        }
        val firstProduct = _uiState.value.products.firstOrNull()
        _uiState.update { cur ->
            cur.copy(
                purchaseFormDraft = PurchaseFormDraft(
                    productId = firstProduct?.id.orEmpty(),
                    productName = firstProduct?.name.orEmpty(),
                    purchaseRateText = firstProduct?.purchasePrice?.stripTrailingZeros()?.toPlainString().orEmpty(),
                    purchaseDate = todayDateString(),
                    branchId = cur.activeBranchId,
                ),
            )
        }
    }

    fun updatePurchaseDraft(transform: (PurchaseFormDraft) -> PurchaseFormDraft) {
        _uiState.update { cur ->
            val draft = cur.purchaseFormDraft ?: return@update cur
            if (draft.isSubmitting || draft.isRequestingApproval || draft.hasUnresolvedAttempt) return@update cur
            cur.copy(purchaseFormDraft = transform(draft).copy(error = null))
        }
    }

    fun setPurchaseDraftAttachment(
        fileName: String,
        contentType: String,
        bytes: ByteArray,
        expectedDraftKey: String? = _uiState.value.purchaseFormDraft?.idempotencyKey,
    ) {
        val error = ExpenseAttachmentValidator.validate(bytes, contentType)
        _uiState.update { cur ->
            val draft = cur.purchaseFormDraft ?: return@update cur
            if (expectedDraftKey != null && draft.idempotencyKey != expectedDraftKey) {
                return@update cur.copy(
                    actionError = ApiError(
                        code = "attachment_target_changed",
                        message = "The purchase draft changed before the file was read.",
                    ),
                )
            }
            if (draft.isSubmitting || draft.isRequestingApproval || draft.hasUnresolvedAttempt) return@update cur
            if (error != null) {
                cur.copy(purchaseFormDraft = draft.copy(error = error))
            } else {
                val upload = PendingAttachmentUpload(
                    fileName = fileName,
                    contentType = contentType.trim().lowercase(),
                    bytes = bytes,
                    branchId = draft.branchId ?: cur.activeBranchId,
                )
                cur.copy(purchaseFormDraft = draft.copy(attachment = upload, error = null))
            }
        }
    }

    fun reportPurchaseAttachmentError(error: ApiError) {
        _uiState.update { cur ->
            val invDraft = cur.purchaseInvoiceFormDraft
            val draft = cur.purchaseFormDraft
            when {
                invDraft != null -> cur.copy(purchaseInvoiceFormDraft = invDraft.copy(error = error))
                draft != null -> cur.copy(purchaseFormDraft = draft.copy(error = error))
                cur.selectedPurchaseInvoice != null -> cur.copy(purchaseInvoiceDetailError = error)
                else -> cur.copy(purchaseDetailError = error)
            }
        }
    }

    fun dismissPurchaseDialog() {
        _uiState.update { cur ->
            val draft = cur.purchaseFormDraft ?: return@update cur
            if (draft.isSubmitting || draft.isRequestingApproval) return@update cur
            cur.copy(
                purchaseFormDraft = null,
                unresolvedPurchaseDraft = if (draft.hasUnresolvedAttempt) draft else null,
            )
        }
    }

    fun discardPurchaseRetryAttempt() {
        _uiState.update { cur ->
            val draft = cur.purchaseFormDraft ?: return@update cur
            if (draft.isSubmitting || draft.isRequestingApproval) return@update cur
            cur.copy(
                purchaseFormDraft = draft.copy(
                    idempotencyKey = UUID.randomUUID().toString(),
                    hasUnresolvedAttempt = false,
                    branchId = cur.activeBranchId,
                    error = null,
                ),
                unresolvedPurchaseDraft = null,
            )
        }
    }

    fun submitPurchase() {
        val draft = _uiState.value.purchaseFormDraft ?: return
        if (draft.isSubmitting || draft.isRequestingApproval) return
        val (gen, session) = sessionVault.snapshotWithGeneration()
        if (session == null) return
        val branchId = draft.branchId ?: session.activeBranchId
        if (branchId.isNullOrBlank()) {
            _uiState.update {
                it.copy(
                    purchaseFormDraft = draft.copy(
                        error = ApiError(code = "branch_required", message = "Select an active shop/godown first."),
                    ),
                )
            }
            return
        }
        val validationError = validatePurchaseDraft(draft)
        if (validationError != null) {
            _uiState.update { it.copy(purchaseFormDraft = draft.copy(error = validationError)) }
            return
        }

        val qty = com.muhaasib.app.core.uom.QuantityUtils.parseDecimal(draft.qtyText)!!
        val rate = parseBoundedNonNegativeMoney(draft.purchaseRateText)!!
        val freight = parseBoundedNonNegativeMoney(draft.freightText.ifBlank { "0" })!!
        val discount = parseBoundedNonNegativeMoney(draft.purchaseDiscountText.ifBlank { "0" })!!
        val tax = parseBoundedNonNegativeMoney(draft.nonCreditableTaxText.ifBlank { "0" })!!
        val other = parseSignedMoney(draft.otherAdjustmentsText.ifBlank { "0" })!!
        val amountPaid = parseBoundedNonNegativeMoney(draft.amountPaidText.ifBlank { "0" })!!
        val purchaseDate = draft.purchaseDate.trim().ifEmpty { todayDateString() }
        val imeis = parseImeiList(draft.imeisText)
        val effectiveMode = if (amountPaid > BigDecimal.ZERO) draft.paymentMode else SupplierPaymentModes.CREDIT
        val linkedSupplier = draft.supplierId?.trim()?.takeIf { it.isNotEmpty() }

        val command = StockInCommand(
            productId = draft.productId.trim(),
            qty = qty,
            purchaseRate = rate,
            supplierId = linkedSupplier,
            supplierName = draft.supplierName.trim().takeIf { it.isNotEmpty() },
            supplierPhone = draft.supplierPhone.trim().takeIf { it.isNotEmpty() },
            supplierAddress = draft.supplierAddress.trim().takeIf { it.isNotEmpty() },
            purchaseDate = purchaseDate,
            supplierInvoiceNo = draft.supplierInvoiceNo.trim().takeIf { it.isNotEmpty() },
            imeis = imeis.takeIf { it.isNotEmpty() },
            freight = freight,
            purchaseDiscount = discount,
            nonCreditableTax = tax,
            otherAdjustments = other,
            amountPaid = amountPaid,
            paymentMode = effectiveMode,
            paymentAccountId = if (amountPaid > BigDecimal.ZERO) draft.paymentAccountId else null,
            documentClassification = draft.documentClassification,
            supplierPaymentApprovalRequestId = if (amountPaid > BigDecimal.ZERO) draft.approvalRequestId else null,
        )

        val frozenDraft = draft.copy(
            branchId = branchId,
            attachment = draft.attachment?.copy(branchId = draft.attachment.branchId ?: branchId),
            isSubmitting = true,
            error = null,
        )
        _uiState.update { it.copy(purchaseFormDraft = frozenDraft) }
        viewModelScope.launch {
            val stockInRes = repository.stockInPurchase(
                branchId = branchId,
                command = command,
                idempotencyKey = frozenDraft.idempotencyKey,
                expectedGeneration = gen,
            )
            if (gen != sessionVault.currentGeneration()) return@launch
            when (stockInRes) {
                is AppResult.Failure -> {
                    val needsApproval = stockInRes.error.code == "supplier_payment_approval_required"
                    val rotateKey = stockInRes.error.isDefinitivePreCommitRejection()
                    val updatedDraft = frozenDraft.copy(
                        isSubmitting = false,
                        needsOwnerApproval = needsApproval || frozenDraft.needsOwnerApproval,
                        hasUnresolvedAttempt = !rotateKey,
                        idempotencyKey = if (rotateKey) UUID.randomUUID().toString() else frozenDraft.idempotencyKey,
                        error = stockInRes.error,
                    )
                    _uiState.update { cur ->
                        cur.copy(
                            purchaseFormDraft = updatedDraft,
                            unresolvedPurchaseDraft = if (updatedDraft.hasUnresolvedAttempt) updatedDraft else null,
                        )
                    }
                }
                is AppResult.Success -> {
                    val createdId = stockInRes.value.purchaseId
                    val pendingAttachment = frozenDraft.attachment?.copy(branchId = branchId)
                    _uiState.update { it.copy(purchaseFormDraft = null, unresolvedPurchaseDraft = null) }
                    catalogueRepository.syncBranchInventory(branchId)
                    catalogueRepository.syncProducts()
                    barcodeRepository.syncAllBarcodes(branchId)
                    refreshReferenceData()
                    loadPurchases(page = 1, append = false)

                    if (pendingAttachment != null && !createdId.isNullOrBlank()) {
                        val uploadRes = repository.uploadPurchaseAttachment(
                            purchaseId = createdId,
                            fileName = pendingAttachment.fileName,
                            contentType = pendingAttachment.contentType,
                            bytes = pendingAttachment.bytes,
                            branchId = pendingAttachment.branchId,
                            idempotencyKey = pendingAttachment.idempotencyKey,
                            expectedGeneration = gen,
                        )
                        if (gen != sessionVault.currentGeneration()) return@launch
                        when (uploadRes) {
                            is AppResult.Success -> _events.tryEmit(SupplierEvent.PURCHASE_RECORDED)
                            is AppResult.Failure -> {
                                _events.tryEmit(SupplierEvent.PURCHASE_RECORDED_ATTACHMENT_FAILED)
                                _uiState.update { cur ->
                                    cur.copy(
                                        failedPurchaseAttachments = cur.failedPurchaseAttachments + (createdId to pendingAttachment),
                                        failedPurchaseAttachment = if (cur.selectedPurchase?.id == createdId) {
                                            pendingAttachment
                                        } else {
                                            cur.failedPurchaseAttachment
                                        },
                                        actionError = uploadRes.error,
                                    )
                                }
                            }
                        }
                    } else {
                        _events.tryEmit(SupplierEvent.PURCHASE_RECORDED)
                    }
                }
            }
        }
    }

    fun requestApprovalForPurchaseDraft() {
        val draft = _uiState.value.purchaseFormDraft ?: return
        if (draft.isRequestingApproval || draft.isSubmitting) return
        val amountPaid = parsePositivePaymentAmount(draft.amountPaidText) ?: run {
            _uiState.update {
                it.copy(
                    purchaseFormDraft = draft.copy(
                        error = ApiError(code = "invalid_amount", message = "Enter a positive upfront amount paid first."),
                    ),
                )
            }
            return
        }
        val (gen, session) = sessionVault.snapshotWithGeneration()
        if (session == null) return
        _uiState.update { it.copy(purchaseFormDraft = draft.copy(isRequestingApproval = true, error = null)) }
        viewModelScope.launch {
            val res = repository.requestSupplierPaymentApproval(
                amount = amountPaid,
                supplierId = draft.supplierId,
                branchId = draft.branchId ?: session.activeBranchId,
                reason = draft.approvalReason.ifBlank { "Upfront purchase payment for ${draft.productName}" },
                metadata = SupplierPaymentApprovalMetadata(
                    supplierId = draft.supplierId,
                    supplierName = draft.supplierName.ifBlank { null },
                    paymentMode = draft.paymentMode,
                    paymentAccountId = draft.paymentAccountId,
                    referenceNo = draft.supplierInvoiceNo.ifBlank { null },
                    source = "purchase_stock_in",
                ),
                expectedGeneration = gen,
            )
            if (gen != sessionVault.currentGeneration()) return@launch
            when (res) {
                is AppResult.Success -> {
                    _uiState.update {
                        it.copy(
                            purchaseFormDraft = draft.copy(
                                isRequestingApproval = false,
                                needsOwnerApproval = true,
                                error = null,
                            ),
                        )
                    }
                    _events.tryEmit(SupplierEvent.APPROVAL_REQUESTED)
                    refreshReferenceData()
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(purchaseFormDraft = draft.copy(isRequestingApproval = false, error = res.error))
                }
            }
        }
    }

    private fun validatePurchaseDraft(draft: PurchaseFormDraft): ApiError? {
        if (draft.productId.isBlank()) {
            return ApiError(code = "product_required", message = "Select a product.")
        }
        val qty = com.muhaasib.app.core.uom.QuantityUtils.parseDecimal(draft.qtyText)
        if (qty == null) {
            return ApiError(code = "invalid_qty", message = "Quantity must be greater than zero (up to 3 decimals).")
        }
        val rate = parseBoundedNonNegativeMoney(draft.purchaseRateText)
            ?: return ApiError(code = "invalid_rate", message = "Enter a valid non-negative purchase rate.")
        val freight = parseBoundedNonNegativeMoney(draft.freightText.ifBlank { "0" })
            ?: return ApiError(code = "invalid_freight", message = "Enter a valid non-negative freight amount.")
        val discount = parseBoundedNonNegativeMoney(draft.purchaseDiscountText.ifBlank { "0" })
            ?: return ApiError(code = "invalid_discount", message = "Enter a valid non-negative discount amount.")
        val tax = parseBoundedNonNegativeMoney(draft.nonCreditableTaxText.ifBlank { "0" })
            ?: return ApiError(code = "invalid_tax", message = "Enter a valid non-negative tax amount.")
        val other = parseSignedMoney(draft.otherAdjustmentsText.ifBlank { "0" })
            ?: return ApiError(code = "invalid_adjustment", message = "Enter a valid adjustment amount.")
        val paid = parseBoundedNonNegativeMoney(draft.amountPaidText.ifBlank { "0" })
            ?: return ApiError(code = "invalid_payment_amount", message = "Enter a valid non-negative amount paid.")

        val preview = LandedCostMath.calculate(qty, rate, freight, discount, tax, other, paid)
            ?: return ApiError(code = "invalid_landed_cost", message = "Total landed purchase cost cannot be negative.")
        if (paid > preview.totalLandedCost) {
            return ApiError(code = "payment_exceeds_total", message = "Amount paid cannot exceed total landed cost.")
        }
        if (paid > BigDecimal.ZERO && draft.paymentMode !in SupplierPaymentModes.paidModes) {
            return ApiError(code = "invalid_payment_mode", message = "Select a valid non-Credit payment mode for upfront payment.")
        }
        val date = draft.purchaseDate.trim().ifEmpty { todayDateString() }
        if (!isValidIsoDate(date)) {
            return ApiError(code = "invalid_date", message = "Enter purchase date in YYYY-MM-DD format.")
        }
        if (draft.documentClassification == PurchaseDocumentClassifications.INVOICED && draft.supplierInvoiceNo.trim().isEmpty()) {
            return ApiError(
                code = "supplier_invoice_no_required",
                message = "Supplier invoice number is required for INVOICED purchases.",
            )
        }
        val imeis = parseImeiList(draft.imeisText)
        if (imeis.isNotEmpty()) {
            if (java.math.BigDecimal.valueOf(imeis.size.toLong()).compareTo(qty) != 0) {
                return ApiError(code = "imei_count_mismatch", message = "IMEI count (${imeis.size}) must match quantity ($qty).")
            }
            if (imeis.map { it.lowercase() }.distinct().size != imeis.size) {
                return ApiError(code = "duplicate_imei", message = "Duplicate IMEIs are not allowed.")
            }
        }
        return null
    }

    fun openPurchaseDetail(purchase: PurchaseItemDto) {
        val (gen, session) = sessionVault.snapshotWithGeneration()
        if (session == null) return
        val reqId = ++purchaseAttachmentsRequestSeq
        _uiState.update { cur ->
            val pendingRetry = cur.failedPurchaseAttachments[purchase.id]
            cur.copy(
                selectedPurchase = purchase,
                selectedPurchaseAttachments = emptyList(),
                isLoadingPurchaseAttachments = true,
                failedPurchaseAttachment = pendingRetry,
                purchaseDetailError = if (pendingRetry != null) {
                    ApiError(
                        code = "attachment_upload_pending_retry",
                        message = "Previous invoice upload (${pendingRetry.fileName}) failed. Tap Retry to upload it.",
                    )
                } else {
                    null
                },
            )
        }
        viewModelScope.launch {
            val res = repository.listPurchaseAttachments(purchase.id, expectedGeneration = gen)
            if (gen != sessionVault.currentGeneration() || reqId != purchaseAttachmentsRequestSeq) return@launch
            when (res) {
                is AppResult.Success -> _uiState.update {
                    it.copy(selectedPurchaseAttachments = res.value, isLoadingPurchaseAttachments = false)
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(isLoadingPurchaseAttachments = false, purchaseDetailError = res.error)
                }
            }
        }
    }

    fun closePurchaseDetail() {
        purchaseAttachmentsRequestSeq++
        _uiState.update {
            it.copy(
                selectedPurchase = null,
                selectedPurchaseAttachments = emptyList(),
                failedPurchaseAttachment = null,
                purchaseDetailError = null,
            )
        }
    }

    fun uploadDetailPurchaseAttachment(
        purchaseId: String,
        fileName: String,
        contentType: String,
        bytes: ByteArray,
    ) {
        val current = _uiState.value
        val error = ExpenseAttachmentValidator.validate(bytes, contentType)
        if (error != null) {
            _uiState.update { cur ->
                if (cur.selectedPurchase?.id == purchaseId) cur.copy(purchaseDetailError = error) else cur.copy(actionError = error)
            }
            return
        }
        val branchId = current.selectedPurchase?.takeIf { it.id == purchaseId }?.branchId ?: current.activeBranchId
        executeDetailAttachmentUpload(
            purchaseId,
            PendingAttachmentUpload(
                fileName = fileName,
                contentType = contentType.trim().lowercase(),
                bytes = bytes,
                branchId = branchId,
            ),
        )
    }

    fun retryDetailPurchaseAttachment() {
        val purchase = _uiState.value.selectedPurchase ?: return
        val pending = _uiState.value.failedPurchaseAttachments[purchase.id]
            ?: _uiState.value.failedPurchaseAttachment
            ?: return
        executeDetailAttachmentUpload(purchase.id, pending)
    }

    private fun executeDetailAttachmentUpload(purchaseId: String, upload: PendingAttachmentUpload) {
        if (_uiState.value.isUploadingPurchaseAttachment) return
        val (gen, session) = sessionVault.snapshotWithGeneration()
        if (session == null) return
        val pinnedBranch = upload.branchId ?: session.activeBranchId
        val pinnedUpload = upload.copy(branchId = pinnedBranch)
        _uiState.update { it.copy(isUploadingPurchaseAttachment = true, purchaseDetailError = null) }
        viewModelScope.launch {
            val res = repository.uploadPurchaseAttachment(
                purchaseId = purchaseId,
                fileName = pinnedUpload.fileName,
                contentType = pinnedUpload.contentType,
                bytes = pinnedUpload.bytes,
                branchId = pinnedBranch,
                idempotencyKey = pinnedUpload.idempotencyKey,
                expectedGeneration = gen,
            )
            if (gen != sessionVault.currentGeneration()) return@launch
            when (res) {
                is AppResult.Success -> {
                    _events.tryEmit(SupplierEvent.ATTACHMENT_UPLOADED)
                    val isSamePurchaseNow = _uiState.value.selectedPurchase?.id == purchaseId
                    if (isSamePurchaseNow) {
                        // Invalidate any older in-flight GET /attachments so it cannot overwrite the new attachment.
                        purchaseAttachmentsRequestSeq++
                    }
                    _uiState.update { cur ->
                        val isSamePurchase = cur.selectedPurchase?.id == purchaseId
                        cur.copy(
                            isUploadingPurchaseAttachment = false,
                            isLoadingPurchaseAttachments = if (isSamePurchase) false else cur.isLoadingPurchaseAttachments,
                            failedPurchaseAttachments = cur.failedPurchaseAttachments - purchaseId,
                            failedPurchaseAttachment = if (isSamePurchase) null else cur.failedPurchaseAttachment,
                            selectedPurchaseAttachments = if (isSamePurchase) {
                                (cur.selectedPurchaseAttachments + res.value).distinctBy { it.id }
                            } else {
                                cur.selectedPurchaseAttachments
                            },
                        )
                    }
                }
                is AppResult.Failure -> _uiState.update { cur ->
                    val isSamePurchase = cur.selectedPurchase?.id == purchaseId
                    cur.copy(
                        isUploadingPurchaseAttachment = false,
                        failedPurchaseAttachments = cur.failedPurchaseAttachments + (purchaseId to pinnedUpload),
                        failedPurchaseAttachment = if (isSamePurchase) pinnedUpload else cur.failedPurchaseAttachment,
                        purchaseDetailError = if (isSamePurchase) res.error else cur.purchaseDetailError,
                    )
                }
            }
        }
    }

    fun openReclassifyDialog(purchase: PurchaseItemDto) {
        _uiState.update { cur ->
            val restored = cur.unresolvedReclassifiesByPurchase[purchase.id]
            cur.copy(
                reclassifyDraft = restored ?: ReclassifyPurchaseDraft(
                    purchase = purchase,
                    supplierInvoiceNo = purchase.supplierInvoiceNo.orEmpty(),
                    branchId = purchase.branchId ?: cur.activeBranchId,
                ),
            )
        }
    }

    fun updateReclassifyDraft(transform: (ReclassifyPurchaseDraft) -> ReclassifyPurchaseDraft) {
        _uiState.update { cur ->
            val draft = cur.reclassifyDraft ?: return@update cur
            if (draft.isSubmitting || draft.hasUnresolvedAttempt) return@update cur
            cur.copy(reclassifyDraft = transform(draft).copy(error = null))
        }
    }

    fun dismissReclassifyDialog() {
        _uiState.update { cur ->
            val draft = cur.reclassifyDraft ?: return@update cur
            if (draft.isSubmitting) return@update cur
            val nextUnresolved = if (draft.hasUnresolvedAttempt) {
                cur.unresolvedReclassifiesByPurchase + (draft.purchase.id to draft)
            } else {
                cur.unresolvedReclassifiesByPurchase - draft.purchase.id
            }
            cur.copy(reclassifyDraft = null, unresolvedReclassifiesByPurchase = nextUnresolved)
        }
    }

    fun discardReclassifyRetryAttempt() {
        _uiState.update { cur ->
            val draft = cur.reclassifyDraft ?: return@update cur
            if (draft.isSubmitting) return@update cur
            cur.copy(
                reclassifyDraft = draft.copy(
                    idempotencyKey = UUID.randomUUID().toString(),
                    hasUnresolvedAttempt = false,
                    error = null,
                ),
                unresolvedReclassifiesByPurchase = cur.unresolvedReclassifiesByPurchase - draft.purchase.id,
            )
        }
    }

    fun submitReclassify() {
        val draft = _uiState.value.reclassifyDraft ?: return
        if (draft.isSubmitting) return
        if (draft.supplierInvoiceNo.trim().isEmpty()) {
            _uiState.update {
                it.copy(
                    reclassifyDraft = draft.copy(
                        error = ApiError(
                            code = "supplier_invoice_no_required",
                            message = "Supplier invoice number is required.",
                        ),
                    ),
                )
            }
            return
        }
        if (draft.reason.trim().isEmpty()) {
            _uiState.update {
                it.copy(
                    reclassifyDraft = draft.copy(
                        error = ApiError(
                            code = "reclassification_reason_required",
                            message = "Reason is required to reclassify to INVOICED.",
                        ),
                    ),
                )
            }
            return
        }
        val (gen, session) = sessionVault.snapshotWithGeneration()
        if (session == null) return
        val pinnedBranch = draft.branchId ?: draft.purchase.branchId ?: session.activeBranchId
        val frozenDraft = draft.copy(branchId = pinnedBranch, isSubmitting = true, error = null)
        _uiState.update { it.copy(reclassifyDraft = frozenDraft) }
        viewModelScope.launch {
            val res = repository.reclassifyPurchaseDocument(
                purchaseId = frozenDraft.purchase.id,
                supplierInvoiceNo = frozenDraft.supplierInvoiceNo,
                reason = frozenDraft.reason,
                expectedRowVersion = frozenDraft.purchase.toExpectedRowVersionIntOrNull(),
                branchId = pinnedBranch,
                idempotencyKey = frozenDraft.idempotencyKey,
                expectedGeneration = gen,
            )
            if (gen != sessionVault.currentGeneration()) return@launch
            when (res) {
                is AppResult.Success -> {
                    val updated = res.value
                    _uiState.update { cur ->
                        val updatedSelected = cur.selectedPurchase?.takeIf { it.id == frozenDraft.purchase.id }?.copy(
                            documentClassification = updated.documentClassification ?: PurchaseDocumentClassifications.INVOICED,
                            supplierInvoiceNo = updated.supplierInvoiceNo ?: frozenDraft.supplierInvoiceNo.trim(),
                            reclassificationReason = updated.reclassificationReason ?: frozenDraft.reason.trim(),
                            reclassifiedAt = updated.reclassifiedAt,
                            rowVersion = updated.rowVersion?.toLong() ?: cur.selectedPurchase.rowVersion,
                        )
                        cur.copy(
                            reclassifyDraft = null,
                            unresolvedReclassifiesByPurchase = cur.unresolvedReclassifiesByPurchase - frozenDraft.purchase.id,
                            selectedPurchase = updatedSelected,
                        )
                    }
                    _events.tryEmit(SupplierEvent.PURCHASE_RECLASSIFIED)
                    loadPurchases(page = 1, append = false)
                }
                is AppResult.Failure -> {
                    if (res.error.code == "purchase_stale_state") {
                        // Fetch fresh purchase row and rotate idempotency key so the retry uses the new rowVersion cleanly.
                        val refreshedRes = repository.listPurchases(
                            productId = frozenDraft.purchase.productId,
                            branchId = frozenDraft.purchase.branchId,
                            fromDate = frozenDraft.purchase.purchaseDate.takeIf { it.isNotBlank() },
                            toDate = frozenDraft.purchase.purchaseDate.takeIf { it.isNotBlank() },
                            page = 1,
                            pageSize = 100,
                            expectedGeneration = gen,
                        )
                        if (gen != sessionVault.currentGeneration()) return@launch
                        val freshPurchase = (refreshedRes as? AppResult.Success)
                            ?.value?.items?.firstOrNull { it.id == frozenDraft.purchase.id }
                        val updatedDraft = frozenDraft.copy(
                            purchase = freshPurchase ?: frozenDraft.purchase,
                            isSubmitting = false,
                            hasUnresolvedAttempt = false,
                            idempotencyKey = UUID.randomUUID().toString(),
                            error = res.error,
                        )
                        _uiState.update { cur ->
                            cur.copy(
                                reclassifyDraft = updatedDraft,
                                unresolvedReclassifiesByPurchase = cur.unresolvedReclassifiesByPurchase - frozenDraft.purchase.id,
                                selectedPurchase = if (freshPurchase != null && cur.selectedPurchase?.id == freshPurchase.id) {
                                    freshPurchase
                                } else {
                                    cur.selectedPurchase
                                },
                            )
                        }
                        loadPurchases(page = 1, append = false)
                        return@launch
                    }
                    val rotateKey = res.error.isDefinitivePreCommitRejection()
                    val updatedDraft = frozenDraft.copy(
                        isSubmitting = false,
                        hasUnresolvedAttempt = !rotateKey,
                        idempotencyKey = if (rotateKey) UUID.randomUUID().toString() else frozenDraft.idempotencyKey,
                        error = res.error,
                    )
                    _uiState.update { cur ->
                        cur.copy(
                            reclassifyDraft = updatedDraft,
                            unresolvedReclassifiesByPurchase = if (updatedDraft.hasUnresolvedAttempt) {
                                cur.unresolvedReclassifiesByPurchase + (updatedDraft.purchase.id to updatedDraft)
                            } else {
                                cur.unresolvedReclassifiesByPurchase - updatedDraft.purchase.id
                            },
                        )
                    }
                }
            }
        }
    }

    // ─── Supplier Returns ─────────────────────────────────────────────────────

    fun selectReturnsSupplier(supplierId: String) {
        if (_uiState.value.returnsSupplierId == supplierId) return
        _uiState.update {
            it.copy(
                returnsSupplierId = supplierId,
                loadedReturnsSupplierId = null,
                ledgerReturns = emptyList(),
                returnsTotalCount = 0,
                returnsPage = 1,
                returnsError = null,
            )
        }
        loadReturnsForSelectedSupplier(page = 1, append = false)
    }

    fun loadReturnsForSelectedSupplier(page: Int = 1, append: Boolean = false) {
        val supplierId = _uiState.value.returnsSupplierId ?: return
        val (gen, session) = sessionVault.snapshotWithGeneration()
        if (session == null) return
        val reqId = ++returnsRequestSeq
        val isNewQuery = !append && _uiState.value.loadedReturnsSupplierId != supplierId
        _uiState.update { cur ->
            cur.copy(
                ledgerReturns = if (isNewQuery) emptyList() else cur.ledgerReturns,
                returnsTotalCount = if (isNewQuery) 0 else cur.returnsTotalCount,
                returnsPage = if (isNewQuery) 1 else cur.returnsPage,
                loadedReturnsSupplierId = if (isNewQuery) supplierId else cur.loadedReturnsSupplierId,
                isLoadingReturns = true,
                returnsError = null,
            )
        }
        viewModelScope.launch {
            val res = repository.listSupplierReturns(
                supplierId = supplierId,
                page = page,
                pageSize = SuppliersAndPurchasesRepository.DEFAULT_PAGE_SIZE,
                expectedGeneration = gen,
            )
            if (gen != sessionVault.currentGeneration() || reqId != returnsRequestSeq) return@launch
            when (res) {
                is AppResult.Success -> {
                    val summaries = res.value.items.map { item ->
                        SupplierReturnSummary(
                            returnId = item.id,
                            supplierId = item.supplierId,
                            supplierName = item.supplierName,
                            returnNumber = item.returnNumber.ifBlank { item.id.take(8) },
                            returnDate = item.returnDate,
                            totalAmount = item.totalAmount,
                            settlementType = item.settlementType.takeIf { it.isNotBlank() },
                            reason = item.reason?.takeIf { it.isNotBlank() } ?: item.notes,
                            isSessionCreated = false,
                        )
                    }
                    _uiState.update { cur ->
                        val merged = if (append) {
                            (cur.ledgerReturns + summaries).distinctBy { it.returnId }
                        } else {
                            summaries
                        }
                        cur.copy(
                            ledgerReturns = merged,
                            returnsTotalCount = res.value.totalCount,
                            returnsPage = res.value.page,
                            loadedReturnsSupplierId = supplierId,
                            isLoadingReturns = false,
                            returnsError = null,
                        )
                    }
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(isLoadingReturns = false, returnsError = res.error)
                }
            }
        }
    }

    fun loadMoreReturns() {
        val st = _uiState.value
        if (st.isLoadingReturns || !st.returnsHasMore) return
        loadReturnsForSelectedSupplier(page = st.returnsPage + 1, append = true)
    }

    fun openCreateReturnDialog(supplierId: String? = _uiState.value.returnsSupplierId) {
        val unresolved = _uiState.value.unresolvedReturnDraft
        if (unresolved != null) {
            _uiState.update { it.copy(returnDraft = unresolved) }
            return
        }
        val targetId = supplierId ?: _uiState.value.suppliers.firstOrNull()?.id.orEmpty()
        _uiState.update { cur ->
            cur.copy(
                returnDraft = SupplierReturnDraft(
                    supplierId = targetId,
                    returnDate = todayDateString(),
                    branchId = cur.activeBranchId,
                ),
            )
        }
    }

    fun updateReturnDraft(transform: (SupplierReturnDraft) -> SupplierReturnDraft) {
        _uiState.update { cur ->
            val draft = cur.returnDraft ?: return@update cur
            if (draft.isSubmitting || draft.hasUnresolvedAttempt) return@update cur
            cur.copy(returnDraft = transform(draft).copy(error = null))
        }
    }

    fun addReturnLine() {
        updateReturnDraft { it.copy(lines = it.lines + ReturnLineDraft()) }
    }

    fun removeReturnLine(localId: String) {
        updateReturnDraft { draft ->
            if (draft.lines.size <= 1) draft else draft.copy(lines = draft.lines.filterNot { it.localId == localId })
        }
    }

    fun updateReturnLine(localId: String, transform: (ReturnLineDraft) -> ReturnLineDraft) {
        updateReturnDraft { draft ->
            draft.copy(
                lines = draft.lines.map { if (it.localId == localId) transform(it) else it },
            )
        }
    }

    fun dismissReturnDialog() {
        _uiState.update { cur ->
            val draft = cur.returnDraft ?: return@update cur
            if (draft.isSubmitting) return@update cur
            cur.copy(
                returnDraft = null,
                unresolvedReturnDraft = if (draft.hasUnresolvedAttempt) draft else null,
            )
        }
    }

    fun discardReturnRetryAttempt() {
        _uiState.update { cur ->
            val draft = cur.returnDraft ?: return@update cur
            if (draft.isSubmitting) return@update cur
            cur.copy(
                returnDraft = draft.copy(
                    idempotencyKey = UUID.randomUUID().toString(),
                    hasUnresolvedAttempt = false,
                    branchId = cur.activeBranchId,
                    error = null,
                ),
                unresolvedReturnDraft = null,
            )
        }
    }

    fun submitSupplierReturn() {
        val draft = _uiState.value.returnDraft ?: return
        if (draft.isSubmitting) return
        val (gen, session) = sessionVault.snapshotWithGeneration()
        if (session == null) return
        val branchId = draft.branchId ?: session.activeBranchId
        if (branchId.isNullOrBlank()) {
            _uiState.update {
                it.copy(returnDraft = draft.copy(error = ApiError("branch_required", "Select an active shop/godown first.")))
            }
            return
        }
        if (draft.supplierId.isBlank()) {
            _uiState.update {
                it.copy(returnDraft = draft.copy(error = ApiError("supplier_required", "Select a supplier.")))
            }
            return
        }
        val returnDate = draft.returnDate.trim().ifEmpty { todayDateString() }
        if (!isValidIsoDate(returnDate)) {
            _uiState.update {
                it.copy(returnDraft = draft.copy(error = ApiError("invalid_date", "Enter return date in YYYY-MM-DD format.")))
            }
            return
        }
        val mappedLines = mutableListOf<ReturnLineInput>()
        for (line in draft.lines) {
            if (line.itemName.trim().isEmpty()) {
                _uiState.update {
                    it.copy(returnDraft = draft.copy(error = ApiError("item_name_required", "Each return line requires an item name.")))
                }
                return
            }
            val qty = com.muhaasib.app.core.uom.QuantityUtils.parseDecimal(line.qtyText)
            if (qty == null) {
                _uiState.update {
                    it.copy(returnDraft = draft.copy(error = ApiError("invalid_qty", "Return quantity must be greater than zero (up to 3 decimals).")))
                }
                return
            }
            val purchasePrice = parseBoundedNonNegativeMoney(line.purchasePriceText.ifBlank { "0" })
                ?: run {
                    _uiState.update {
                        it.copy(returnDraft = draft.copy(error = ApiError("invalid_price", "Enter a valid non-negative purchase price.")))
                    }
                    return
                }
            val returnRate = parseBoundedNonNegativeMoney(line.returnRateText.ifBlank { "0" })
                ?: run {
                    _uiState.update {
                        it.copy(returnDraft = draft.copy(error = ApiError("invalid_rate", "Enter a valid non-negative return rate.")))
                    }
                    return
                }
            val imeis = parseImeiList(line.imeisText)
            if (imeis.isNotEmpty() && java.math.BigDecimal.valueOf(imeis.size.toLong()).compareTo(qty) != 0) {
                _uiState.update {
                    it.copy(returnDraft = draft.copy(error = ApiError("imei_count_mismatch", "IMEI count must match return quantity.")))
                }
                return
            }
            mappedLines += ReturnLineInput(
                productId = line.productId?.trim()?.takeIf { it.isNotEmpty() },
                itemName = line.itemName.trim(),
                qty = qty,
                purchasePrice = purchasePrice,
                returnRate = returnRate,
                imeiNumbers = imeis.takeIf { it.isNotEmpty() },
            )
        }
        val supplierName = _uiState.value.suppliers.find { it.id == draft.supplierId }?.name.orEmpty()
        val frozenDraft = draft.copy(branchId = branchId, isSubmitting = true, error = null)
        _uiState.update { it.copy(returnDraft = frozenDraft) }
        viewModelScope.launch {
            val res = repository.createSupplierReturn(
                branchId = branchId,
                supplierId = frozenDraft.supplierId,
                returnDate = returnDate,
                lines = mappedLines,
                settlementType = frozenDraft.settlementType,
                reason = frozenDraft.reason,
                notes = frozenDraft.notes,
                idempotencyKey = frozenDraft.idempotencyKey,
                expectedGeneration = gen,
            )
            if (gen != sessionVault.currentGeneration()) return@launch
            when (res) {
                is AppResult.Success -> {
                    val created = res.value
                    val summary = SupplierReturnSummary(
                        returnId = created.returnId,
                        supplierId = frozenDraft.supplierId,
                        supplierName = supplierName,
                        returnNumber = created.returnNumber.ifBlank { created.returnId.take(8) },
                        returnDate = returnDate,
                        totalAmount = created.totalAmount,
                        settlementType = frozenDraft.settlementType,
                        reason = frozenDraft.reason.ifBlank { frozenDraft.notes.ifBlank { null } },
                        isSessionCreated = true,
                    )
                    _uiState.update { cur ->
                        cur.copy(
                            returnDraft = null,
                            unresolvedReturnDraft = null,
                            returnsSupplierId = frozenDraft.supplierId,
                            sessionCreatedReturns = listOf(summary) + cur.sessionCreatedReturns.filterNot { it.returnId == summary.returnId },
                        )
                    }
                    _events.tryEmit(SupplierEvent.RETURN_CREATED)
                    catalogueRepository.syncBranchInventory(branchId)
                    loadReturnsForSelectedSupplier(page = 1, append = false)
                    _uiState.value.selectedSupplier?.takeIf { it.id == frozenDraft.supplierId }?.let { openSupplierDetail(it) }
                }
                is AppResult.Failure -> {
                    val rotateKey = res.error.isDefinitivePreCommitRejection()
                    val updatedDraft = frozenDraft.copy(
                        isSubmitting = false,
                        hasUnresolvedAttempt = !rotateKey,
                        idempotencyKey = if (rotateKey) UUID.randomUUID().toString() else frozenDraft.idempotencyKey,
                        error = res.error,
                    )
                    _uiState.update { cur ->
                        cur.copy(
                            returnDraft = updatedDraft,
                            unresolvedReturnDraft = if (updatedDraft.hasUnresolvedAttempt) updatedDraft else null,
                        )
                    }
                }
            }
        }
    }

    fun printReturnNotePdf(returnSummary: SupplierReturnSummary) {
        if (_uiState.value.busyReturnId != null) return
        val (gen, session) = sessionVault.snapshotWithGeneration()
        if (session == null) return
        _uiState.update { it.copy(busyReturnId = returnSummary.returnId, returnsError = null) }
        viewModelScope.launch {
            val res = repository.downloadReturnNotePdf(
                returnId = returnSummary.returnId,
                branchId = session.activeBranchId,
                expectedGeneration = gen,
            )
            if (gen != sessionVault.currentGeneration()) return@launch
            when (res) {
                is AppResult.Success -> {
                    _uiState.update { it.copy(busyReturnId = null) }
                    _returnNotePdfEvents.tryEmit("return-${returnSummary.returnNumber}" to res.value)
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(busyReturnId = null, returnsError = res.error)
                }
            }
        }
    }

    fun archiveReturnNotePdf(returnSummary: SupplierReturnSummary) {
        if (_uiState.value.busyReturnId != null) return
        val (gen, session) = sessionVault.snapshotWithGeneration()
        if (session == null) return
        val idempotencyKey = _uiState.value.archiveIdempotencyKeysByReturnId[returnSummary.returnId]
            ?: UUID.randomUUID().toString()
        _uiState.update { cur ->
            cur.copy(
                busyReturnId = returnSummary.returnId,
                returnsError = null,
                archiveIdempotencyKeysByReturnId = cur.archiveIdempotencyKeysByReturnId + (returnSummary.returnId to idempotencyKey),
            )
        }
        viewModelScope.launch {
            val res = repository.archiveReturnNotePdf(
                returnId = returnSummary.returnId,
                branchId = session.activeBranchId,
                idempotencyKey = idempotencyKey,
                expectedGeneration = gen,
            )
            if (gen != sessionVault.currentGeneration()) return@launch
            when (res) {
                is AppResult.Success -> {
                    _uiState.update { cur ->
                        cur.copy(
                            busyReturnId = null,
                            archiveIdempotencyKeysByReturnId = cur.archiveIdempotencyKeysByReturnId - returnSummary.returnId,
                        )
                    }
                    _events.tryEmit(SupplierEvent.RETURN_PDF_ARCHIVED)
                }
                is AppResult.Failure -> {
                    val rotateKey = res.error.isDefinitivePreCommitRejection()
                    _uiState.update { cur ->
                        cur.copy(
                            busyReturnId = null,
                            archiveIdempotencyKeysByReturnId = if (rotateKey) {
                                cur.archiveIdempotencyKeysByReturnId - returnSummary.returnId
                            } else {
                                cur.archiveIdempotencyKeysByReturnId
                            },
                            returnsError = res.error,
                        )
                    }
                }
            }
        }
    }

    // ─── Error Dismissal ──────────────────────────────────────────────────────

    fun dismissSuppliersError() = _uiState.update { it.copy(suppliersError = null) }
    fun dismissSupplierDetailError() = _uiState.update { it.copy(supplierDetailError = null) }
    fun dismissPurchasesError() = _uiState.update { it.copy(purchasesError = null, purchaseInvoicesError = null) }
    fun dismissPurchaseDetailError() = _uiState.update { it.copy(purchaseDetailError = null, purchaseInvoiceDetailError = null) }
    fun dismissReturnsError() = _uiState.update { it.copy(returnsError = null) }
    fun dismissActionError() = _uiState.update { it.copy(actionError = null) }
}
