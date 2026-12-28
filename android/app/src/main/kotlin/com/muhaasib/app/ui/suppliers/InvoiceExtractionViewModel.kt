package com.muhaasib.app.ui.suppliers

import android.content.Context
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.muhaasib.app.api.generated.models.PurchaseExtractionDraftDto
import com.muhaasib.app.api.generated.models.PurchaseExtractionDraftSummaryDto
import com.muhaasib.app.api.generated.models.ReviewedInvoiceLineInputNewProduct
import com.muhaasib.app.api.generated.models.ReviewedInvoicePayload
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.ClockProvider
import com.muhaasib.app.core.network.MuhaasibJson
import com.muhaasib.app.core.network.NetworkMonitor
import com.muhaasib.app.core.security.SessionVault
import com.muhaasib.app.data.local.ProductCacheEntity
import com.muhaasib.app.data.repository.BarcodeRepository
import com.muhaasib.app.data.repository.CatalogueAndInventoryRepository
import com.muhaasib.app.data.repository.ExpenseAttachmentValidator
import com.muhaasib.app.data.repository.ExtractedInvoiceJson
import com.muhaasib.app.data.repository.ExtractionDraftStatuses
import com.muhaasib.app.data.repository.InvoiceExtractionRepository
import com.muhaasib.app.data.repository.PurchaseDocumentClassifications
import com.muhaasib.app.data.repository.SupplierDto
import com.muhaasib.app.data.repository.SupplierPaymentModes
import com.muhaasib.app.data.repository.SuppliersAndPurchasesRepository
import com.muhaasib.app.data.repository.buildReviewedInvoiceLineInput
import com.muhaasib.app.ocr.InvoiceOcrBridge
import com.muhaasib.app.ocr.InvoiceOcrEngineProvider
import com.muhaasib.app.ocr.OcrCatalogueItem
import com.muhaasib.app.ocr.OcrExtractionResult
import com.muhaasib.app.ocr.OcrPreferences
import dagger.hilt.android.lifecycle.HiltViewModel
import dagger.hilt.android.qualifiers.ApplicationContext
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import java.math.BigDecimal
import java.math.RoundingMode
import java.security.MessageDigest
import java.time.Instant
import java.time.LocalDate
import java.time.ZoneId
import java.util.Locale
import java.util.UUID
import javax.inject.Inject

enum class InvoiceExtractionStep {
    CAPTURE_OR_DRAFTS,
    REVIEW_AND_EDIT,
    CONFIRM_AND_POST,
}

enum class InvoiceExtractionEvent {
    DRAFT_SAVED,
    REVIEW_SAVED,
    POSTED,
    REJECTED,
}

data class ExtractedReviewLineDraft(
    val localId: String = UUID.randomUUID().toString(),
    val sourceLineNumber: Int? = null,
    val rawDescription: String = "",
    val productId: String = "",
    val productName: String = "",
    val productVariantId: String? = null,
    val variantName: String? = null,
    val matchStatus: String = "UNMATCHED",
    val matchConfidencePercent: Int = 0,
    val originallyUncertain: Boolean = false,
    val uncertainMatchAcknowledged: Boolean = false,
    val qtyText: String = "1",
    val unit: String = "pcs",
    val purchaseRateText: String = "0",
    val lineDiscountText: String = "0",
    val hsnCode: String = "",
    val gstRateText: String = "0",
    val isTaxCreditable: Boolean = true,
    val mrpText: String = "",
    val isNewProduct: Boolean = false,
    val newProductName: String = "",
    val newProductCategory: String = "",
    val newProductSellPriceText: String = "",
    val newProductExchangePriceText: String = "",
    val newProductBarcode: String = "",
) {
    val requiresAttention: Boolean
        get() = if (isNewProduct) {
            newProductName.isBlank()
        } else {
            productId.isBlank() || (originallyUncertain && !uncertainMatchAcknowledged)
        }
}

data class InvoiceExtractionUiState(
    val isModuleCompiledIn: Boolean = false,
    val isBackendEnabled: Boolean = false,
    val isLocalOcrEnabled: Boolean = true,
    val isAiFallbackEnabled: Boolean = true,
    val isSheetOpen: Boolean = false,
    val step: InvoiceExtractionStep = InvoiceExtractionStep.CAPTURE_OR_DRAFTS,
    val isLoadingStatus: Boolean = false,
    val isLoadingDrafts: Boolean = false,
    val isExtracting: Boolean = false,
    val isSubmitting: Boolean = false,
    val isOnline: Boolean = true,
    val drafts: List<PurchaseExtractionDraftSummaryDto> = emptyList(),
    val activeDraft: PurchaseExtractionDraftDto? = null,
    val localPreviewOnly: OcrExtractionResult? = null,
    val rawOcrText: String = "",
    val showRawOcrText: Boolean = false,
    val sourceFileName: String = "",
    val templateId: String? = null,
    val mathVerified: Boolean = false,
    val mathDiscrepancy: BigDecimal? = null,
    val usedAiFallback: Boolean = false,
    val aiFallbackNote: String? = null,
    val supplierId: String? = null,
    val supplierName: String = "",
    val supplierGstin: String = "",
    val supplierPhone: String = "",
    val supplierInvoiceNo: String = "",
    val purchaseDate: String = "",
    val documentClassification: String = PurchaseDocumentClassifications.UNBILLED,
    val freightText: String = "0",
    val purchaseDiscountText: String = "0",
    val otherAdjustmentsText: String = "0",
    val printedBillTotalText: String = "",
    val amountPaidText: String = "0",
    val paymentMode: String = SupplierPaymentModes.CREDIT,
    val lines: List<ExtractedReviewLineDraft> = emptyList(),
    val humanConfirmedChecked: Boolean = false,
    val duplicateOverrideReason: String = "",
    val rejectReasonText: String = "",
    val showRejectDialog: Boolean = false,
    val suppliers: List<SupplierDto> = emptyList(),
    val cachedProducts: List<ProductCacheEntity> = emptyList(),
    val error: ApiError? = null,
) {
    val isAvailable: Boolean
        get() = isModuleCompiledIn && isBackendEnabled && isLocalOcrEnabled

    val pendingDraftCount: Int
        get() = drafts.count {
            it.status == ExtractionDraftStatuses.DRAFT_PENDING_REVIEW ||
                it.status == ExtractionDraftStatuses.REVIEWED_AWAITING_CONFIRMATION
        }
}

@HiltViewModel
class InvoiceExtractionViewModel @Inject constructor(
    @ApplicationContext private val context: Context,
    private val extractionRepo: InvoiceExtractionRepository,
    private val catalogueRepo: CatalogueAndInventoryRepository,
    private val barcodeRepo: BarcodeRepository,
    private val suppliersRepo: SuppliersAndPurchasesRepository,
    private val ocrPreferences: OcrPreferences,
    private val sessionVault: SessionVault,
    private val networkMonitor: NetworkMonitor,
    private val clockProvider: ClockProvider,
) : ViewModel() {

    private data class IdempotentActionKey(
        val fingerprint: String,
        val key: String,
    )

    private val ocrBridge: InvoiceOcrBridge = InvoiceOcrEngineProvider.create(context)
    private var lastObservedBranchId: String? = sessionVault.getSession()?.activeBranchId
    private var createDraftIdempotencyKey: IdempotentActionKey? = null
    private var saveReviewIdempotencyKey: IdempotentActionKey? = null
    private var confirmPostIdempotencyKey: IdempotentActionKey? = null
    private var rejectDraftIdempotencyKey: IdempotentActionKey? = null

    private val _uiState = MutableStateFlow(
        InvoiceExtractionUiState(
            isModuleCompiledIn = ocrBridge.isModulePresent,
            isLocalOcrEnabled = ocrPreferences.load().enableInvoiceOcr,
            isAiFallbackEnabled = ocrPreferences.load().enableOnDeviceAiFallback,
            isOnline = networkMonitor.isOnline.value,
            purchaseDate = todayIso(),
        ),
    )
    val uiState: StateFlow<InvoiceExtractionUiState> = _uiState.asStateFlow()

    private val _events = MutableSharedFlow<InvoiceExtractionEvent>(extraBufferCapacity = 4)
    val events: SharedFlow<InvoiceExtractionEvent> = _events.asSharedFlow()

    init {
        viewModelScope.launch {
            networkMonitor.isOnline.collect { online ->
                _uiState.update { it.copy(isOnline = online) }
            }
        }
        viewModelScope.launch {
            ocrPreferences.flags.collect { flags ->
                _uiState.update {
                    it.copy(
                        isLocalOcrEnabled = flags.enableInvoiceOcr,
                        isAiFallbackEnabled = flags.enableOnDeviceAiFallback,
                    )
                }
            }
        }
        viewModelScope.launch {
            sessionVault.sessionFlow
                .map { it?.activeBranchId }
                .distinctUntilChanged()
                .collect { branchId ->
                    if (branchId != lastObservedBranchId) {
                        lastObservedBranchId = branchId
                        if (branchId == null) {
                            _uiState.update {
                                it.copy(
                                    drafts = emptyList(),
                                    activeDraft = null,
                                    localPreviewOnly = null,
                                    suppliers = emptyList(),
                                    step = InvoiceExtractionStep.CAPTURE_OR_DRAFTS,
                                )
                            }
                        } else {
                            _uiState.update { cur ->
                                val staleDraft = cur.activeDraft?.branchId != null && cur.activeDraft.branchId != branchId
                                cur.copy(
                                    drafts = emptyList(),
                                    activeDraft = if (staleDraft) null else cur.activeDraft,
                                    localPreviewOnly = if (staleDraft) null else cur.localPreviewOnly,
                                    step = if (staleDraft) InvoiceExtractionStep.CAPTURE_OR_DRAFTS else cur.step,
                                    error = if (staleDraft) null else cur.error,
                                )
                            }
                            if (_uiState.value.isAvailable) {
                                loadDrafts()
                                loadSuppliersAndProducts()
                            } else if (ocrBridge.isModulePresent && _uiState.value.isLocalOcrEnabled) {
                                refreshAvailabilityAndDrafts()
                            }
                        }
                    }
                }
        }
        refreshAvailabilityAndDrafts()
    }

    fun refreshAvailabilityAndDrafts() {
        if (!ocrBridge.isModulePresent) {
            _uiState.update { it.copy(isBackendEnabled = false, drafts = emptyList()) }
            return
        }
        viewModelScope.launch {
            val gen = sessionVault.currentGeneration()
            _uiState.update { it.copy(isLoadingStatus = true) }
            val enabled = extractionRepo.getStatus(expectedGeneration = gen)
            _uiState.update { it.copy(isBackendEnabled = enabled, isLoadingStatus = false) }
            if (enabled) {
                loadDrafts()
                loadSuppliersAndProducts()
            }
        }
    }

    fun openSheet() {
        if (!_uiState.value.isAvailable) return
        _uiState.update {
            it.copy(
                isSheetOpen = true,
                step = InvoiceExtractionStep.CAPTURE_OR_DRAFTS,
                error = null,
                humanConfirmedChecked = false,
            )
        }
        loadDrafts()
        loadSuppliersAndProducts()
    }

    fun closeSheet() {
        if (_uiState.value.isSubmitting || _uiState.value.isExtracting) return
        _uiState.update {
            it.copy(
                isSheetOpen = false,
                activeDraft = null,
                localPreviewOnly = null,
                showRejectDialog = false,
                rejectReasonText = "",
                humanConfirmedChecked = false,
                error = null,
            )
        }
    }

    fun backToDraftList() {
        if (_uiState.value.isSubmitting || _uiState.value.isExtracting) return
        _uiState.update {
            it.copy(
                step = InvoiceExtractionStep.CAPTURE_OR_DRAFTS,
                activeDraft = null,
                localPreviewOnly = null,
                humanConfirmedChecked = false,
                showRejectDialog = false,
                error = null,
            )
        }
        loadDrafts()
    }

    fun toggleRawOcrText() {
        _uiState.update { it.copy(showRawOcrText = !it.showRawOcrText) }
    }

    fun loadDrafts() {
        if (!_uiState.value.isAvailable) return
        val branchId = sessionVault.getSession()?.activeBranchId
        val gen = sessionVault.currentGeneration()
        viewModelScope.launch {
            _uiState.update { it.copy(isLoadingDrafts = true) }
            when (val res = extractionRepo.listDrafts(branchId = branchId, expectedGeneration = gen)) {
                is AppResult.Success -> _uiState.update {
                    it.copy(drafts = res.value.items.orEmpty(), isLoadingDrafts = false)
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(isLoadingDrafts = false, error = res.error)
                }
            }
        }
    }

    private fun loadSuppliersAndProducts() {
        val gen = sessionVault.currentGeneration()
        viewModelScope.launch {
            val cached = safeObserveProductsFirst()
            _uiState.update { cur ->
                val byId = cached.associateBy { it.id }
                val backfilledLines = if (cur.activeDraft != null && cached.isNotEmpty()) {
                    cur.lines.map { line ->
                        if (!line.isNewProduct && line.productId.isNotBlank() && line.productName.isBlank()) {
                            byId[line.productId]?.let { p -> line.copy(productName = p.name) } ?: line
                        } else {
                            line
                        }
                    }
                } else {
                    cur.lines
                }
                cur.copy(cachedProducts = cached, lines = backfilledLines)
            }
            when (val supRes = suppliersRepo.listSuppliers(page = 1, pageSize = 100, expectedGeneration = gen)) {
                is AppResult.Success -> _uiState.update { it.copy(suppliers = supRes.value.items) }
                is AppResult.Failure -> Unit
            }
        }
    }

    fun extractDocument(fileName: String, declaredMimeType: String, bytes: ByteArray) {
        if (!_uiState.value.isAvailable || _uiState.value.isExtracting) return
        val canonicalMime = declaredMimeType.substringBefore(';').trim().lowercase(Locale.ROOT)
        val validationError = ExpenseAttachmentValidator.validate(bytes, canonicalMime)
        if (validationError != null) {
            _uiState.update { it.copy(error = validationError) }
            return
        }
        val branchId = sessionVault.getSession()?.activeBranchId?.takeIf { it.isNotBlank() }
        if (branchId == null) {
            _uiState.update { it.copy(error = ApiError("branch_context_required", "Select a shop/branch first.")) }
            return
        }

        val gen = sessionVault.currentGeneration()
        viewModelScope.launch {
            _uiState.update { it.copy(isExtracting = true, error = null, sourceFileName = fileName) }
            val candidates = buildCatalogueCandidates(gen)
            val extraction = try {
                ocrBridge.extractInvoice(
                    fileBytes = bytes,
                    mimeType = canonicalMime,
                    catalogue = candidates,
                    allowAiFallback = _uiState.value.isAiFallbackEnabled,
                )
            } catch (ce: CancellationException) {
                throw ce
            } catch (ex: Exception) {
                _uiState.update {
                    it.copy(
                        isExtracting = false,
                        error = ApiError("ocr_extraction_failed", ex.message ?: "Failed to read invoice on device."),
                    )
                }
                return@launch
            }

            if (!networkMonitor.isOnline.value) {
                val docClass = extraction.documentClassification?.takeIf { it in PurchaseDocumentClassifications.all }
                    ?: if (!extraction.supplierInvoiceNo.isNullOrBlank()) PurchaseDocumentClassifications.INVOICED else PurchaseDocumentClassifications.UNBILLED
                _uiState.update {
                    it.copy(
                        isExtracting = false,
                        localPreviewOnly = extraction,
                        rawOcrText = extraction.rawOcrText,
                        templateId = extraction.templateId,
                        mathVerified = extraction.mathVerified,
                        mathDiscrepancy = extraction.mathDiscrepancy,
                        usedAiFallback = extraction.usedAiFallback,
                        aiFallbackNote = extraction.aiFallbackNote,
                        supplierName = extraction.supplierName.orEmpty(),
                        supplierGstin = extraction.supplierGstin.orEmpty(),
                        supplierPhone = extraction.supplierPhone.orEmpty(),
                        supplierInvoiceNo = extraction.supplierInvoiceNo.orEmpty(),
                        purchaseDate = extraction.purchaseDateIso ?: todayIso(),
                        documentClassification = docClass,
                        freightText = extraction.freight?.toPlainString() ?: "0",
                        purchaseDiscountText = extraction.purchaseDiscount?.toPlainString() ?: "0",
                        otherAdjustmentsText = extraction.otherAdjustments?.toPlainString() ?: "0",
                        printedBillTotalText = extraction.printedBillTotal?.toPlainString().orEmpty(),
                        lines = extraction.lines.map(::toReviewLine),
                        error = ApiError(
                            "offline_draft_upload_required",
                            "Extracted on-device. Go online to save draft and preserve the source document before posting.",
                        ),
                    )
                }
                return@launch
            }

            val extractionMeta = buildString {
                append(branchId).append('|')
                append(canonicalMime).append('|')
                append(fileName).append('|')
                append(extraction.engineName).append('|')
                append(extraction.engineVersion).append('|')
                append(extraction.usedAiFallback).append('|')
                append(extraction.supplierInvoiceNo.orEmpty()).append('|')
                append(extraction.printedBillTotal?.toPlainString().orEmpty()).append('|')
                append(extraction.rawOcrText).append('|')
                extraction.lines.forEach { l ->
                    append(l.lineNumber).append(':')
                    append(l.rawDescription).append(':')
                    append(l.qty?.toPlainString().orEmpty()).append(':')
                    append(l.purchaseRate?.toPlainString().orEmpty()).append(':')
                    append(l.lineDiscount?.toPlainString().orEmpty()).append(':')
                    append(l.gstRate?.toPlainString().orEmpty()).append(':')
                    append(l.mrp?.toPlainString().orEmpty()).append(':')
                    append(l.matchedProductId.orEmpty()).append(';')
                }
            }
            val createKeyEntry = resolveIdempotencyKey(
                current = createDraftIdempotencyKey,
                fingerprint = sha256BytesHex(bytes, extractionMeta),
            )
            createDraftIdempotencyKey = createKeyEntry

            when (
                val uploadRes = extractionRepo.createDraftFromOcr(
                    branchId = branchId,
                    fileName = fileName,
                    contentType = canonicalMime,
                    fileBytes = bytes,
                    extraction = extraction,
                    idempotencyKey = createKeyEntry.key,
                    expectedGeneration = gen,
                )
            ) {
                is AppResult.Success -> {
                    createDraftIdempotencyKey = null
                    saveReviewIdempotencyKey = null
                    confirmPostIdempotencyKey = null
                    rejectDraftIdempotencyKey = null
                    populateFromDraft(uploadRes.value, extraction.supplierInvoiceNo)
                    _uiState.update { it.copy(isExtracting = false) }
                    _events.tryEmit(InvoiceExtractionEvent.DRAFT_SAVED)
                    loadDrafts()
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(isExtracting = false, error = uploadRes.error)
                }
            }
        }
    }

    fun openExistingDraft(draftId: String) {
        val gen = sessionVault.currentGeneration()
        viewModelScope.launch {
            _uiState.update { it.copy(isLoadingDrafts = true, error = null) }
            when (val res = extractionRepo.getDraftById(draftId, expectedGeneration = gen)) {
                is AppResult.Success -> {
                    populateFromDraft(res.value)
                    _uiState.update { it.copy(isLoadingDrafts = false) }
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(isLoadingDrafts = false, error = res.error)
                }
            }
        }
    }

    private fun populateFromDraft(draft: PurchaseExtractionDraftDto, fallbackInvoiceNo: String? = null) {
        val extracted = draft.extractedPayloadJson?.takeIf { it.isNotBlank() }?.let { raw ->
            runCatching {
                MuhaasibJson.instance.decodeFromString(ExtractedInvoiceJson.serializer(), raw)
            }.getOrNull()
        }
        val reviewed = draft.reviewedPayloadJson?.takeIf { it.isNotBlank() }?.let { raw ->
            runCatching {
                MuhaasibJson.instance.decodeFromString(ReviewedInvoicePayload.serializer(), raw)
            }.getOrNull()
        }

        val extractedByLineNo = extracted?.lines.orEmpty().associateBy { it.lineNumber }
        val cachedProductsById = _uiState.value.cachedProducts.associateBy { it.id }

        val invoiceNo: String
        val classification: String
        val supplierId: String?
        val supplierName: String
        val supplierGstin: String
        val supplierPhone: String
        val purchaseDate: String
        val freightText: String
        val purchaseDiscountText: String
        val otherAdjustmentsText: String
        val printedBillTotalText: String
        val amountPaidText: String
        val paymentMode: String
        val duplicateOverrideReason: String
        val lines: List<ExtractedReviewLineDraft>

        if (reviewed != null) {
            invoiceNo = reviewed.supplierInvoiceNo.orEmpty()
            classification = reviewed.documentClassification?.takeIf { it in PurchaseDocumentClassifications.all }
                ?: if (invoiceNo.isNotBlank()) {
                    PurchaseDocumentClassifications.INVOICED
                } else {
                    PurchaseDocumentClassifications.UNBILLED
                }
            supplierId = reviewed.supplierId
            supplierName = reviewed.supplierName.orEmpty()
            supplierGstin = reviewed.supplierGstin.orEmpty()
            supplierPhone = reviewed.supplierPhone.orEmpty()
            purchaseDate = reviewed.purchaseDate?.takeIf { it.isNotBlank() }
                ?: draft.purchaseDate ?: extracted?.purchaseDate ?: todayIso()
            freightText = reviewed.freight?.toPlainString() ?: "0"
            purchaseDiscountText = reviewed.purchaseDiscount?.toPlainString() ?: "0"
            otherAdjustmentsText = reviewed.otherAdjustments?.toPlainString() ?: "0"
            printedBillTotalText = reviewed.printedBillTotal?.toPlainString().orEmpty()
            amountPaidText = reviewed.amountPaid?.toPlainString() ?: "0"
            paymentMode = reviewed.paymentMode?.takeIf { it.isNotBlank() } ?: SupplierPaymentModes.CREDIT
            duplicateOverrideReason = reviewed.duplicateOverrideReason.orEmpty()
            lines = reviewed.lines.orEmpty().map { rl ->
                val extLine = rl.sourceLineNumber?.let { extractedByLineNo[it] }
                val np = rl.newProduct
                val isNew = np != null
                val productId = if (isNew) "" else rl.productId.orEmpty()
                val resolvedProductName = if (isNew) {
                    ""
                } else {
                    cachedProductsById[productId]?.name
                        ?: extLine?.matchedProductName?.takeIf { extLine.matchedProductId == productId }
                        ?: ""
                }
                val resolvedVariantName = if (isNew) {
                    null
                } else {
                    extLine?.matchedVariantName?.takeIf { extLine.matchedProductVariantId == rl.productVariantId }
                }
                ExtractedReviewLineDraft(
                    sourceLineNumber = rl.sourceLineNumber,
                    rawDescription = extLine?.rawDescription.orEmpty(),
                    productId = productId,
                    productName = resolvedProductName,
                    productVariantId = if (isNew) null else rl.productVariantId,
                    variantName = resolvedVariantName,
                    matchStatus = extLine?.matchStatus ?: if (isNew) "NEW_PRODUCT" else "MATCHED",
                    matchConfidencePercent = extLine?.matchConfidencePercent ?: 0,
                    originallyUncertain = extLine?.isUncertain == true,
                    uncertainMatchAcknowledged = rl.uncertainMatchAcknowledged == true || isNew || (extLine?.isUncertain != true),
                    qtyText = rl.qty?.stripTrailingZeros()?.toPlainString() ?: "1",
                    unit = rl.unit ?: np?.unitOfMeasure ?: extLine?.unit ?: "pcs",
                    purchaseRateText = rl.purchaseRate?.toPlainString() ?: "0",
                    lineDiscountText = rl.lineDiscount?.toPlainString() ?: "0",
                    hsnCode = rl.hsnCode ?: np?.hsnCode.orEmpty(),
                    gstRateText = (rl.gstRate ?: np?.gstRate)?.stripTrailingZeros()?.toPlainString() ?: "0",
                    isTaxCreditable = rl.isTaxCreditable ?: (classification != PurchaseDocumentClassifications.UNBILLED),
                    mrpText = np?.mrp?.toPlainString() ?: extLine?.mrp?.toPlainString().orEmpty(),
                    isNewProduct = isNew,
                    newProductName = np?.name.orEmpty(),
                    newProductCategory = np?.category.orEmpty(),
                    newProductSellPriceText = np?.sellPrice?.toPlainString().orEmpty(),
                    newProductExchangePriceText = np?.exchangePrice?.toPlainString().orEmpty(),
                    newProductBarcode = np?.barcode.orEmpty(),
                )
            }.ifEmpty {
                extractedLinesToDrafts(extracted, classification)
            }
        } else {
            invoiceNo = draft.supplierInvoiceNo ?: extracted?.supplierInvoiceNo ?: fallbackInvoiceNo.orEmpty()
            classification = extracted?.documentClassification?.takeIf { it in PurchaseDocumentClassifications.all }
                ?: if (invoiceNo.isNotBlank()) {
                    PurchaseDocumentClassifications.INVOICED
                } else {
                    PurchaseDocumentClassifications.UNBILLED
                }
            supplierId = null
            supplierName = draft.supplierName ?: extracted?.supplierName.orEmpty()
            supplierGstin = extracted?.supplierGstin.orEmpty()
            supplierPhone = extracted?.supplierPhone.orEmpty()
            purchaseDate = draft.purchaseDate ?: extracted?.purchaseDate ?: todayIso()
            freightText = extracted?.freight?.toPlainString() ?: "0"
            purchaseDiscountText = extracted?.purchaseDiscount?.toPlainString() ?: "0"
            otherAdjustmentsText = extracted?.otherAdjustments?.toPlainString() ?: "0"
            printedBillTotalText = extracted?.printedBillTotal?.toPlainString().orEmpty()
            amountPaidText = "0"
            paymentMode = SupplierPaymentModes.CREDIT
            duplicateOverrideReason = ""
            lines = extractedLinesToDrafts(extracted, classification)
        }

        val targetStep = if (draft.status == ExtractionDraftStatuses.REVIEWED_AWAITING_CONFIRMATION) {
            InvoiceExtractionStep.CONFIRM_AND_POST
        } else {
            InvoiceExtractionStep.REVIEW_AND_EDIT
        }

        _uiState.update {
            it.copy(
                activeDraft = draft,
                localPreviewOnly = null,
                step = targetStep,
                sourceFileName = draft.sourceAttachment?.originalFileName.orEmpty(),
                rawOcrText = draft.rawOcrText.orEmpty(),
                templateId = extracted?.templateId,
                mathVerified = extracted?.mathVerified == true,
                mathDiscrepancy = extracted?.mathDiscrepancy,
                usedAiFallback = extracted?.usedAiFallback == true,
                aiFallbackNote = extracted?.aiFallbackNote,
                supplierId = supplierId,
                supplierName = supplierName,
                supplierGstin = supplierGstin,
                supplierPhone = supplierPhone,
                supplierInvoiceNo = invoiceNo,
                purchaseDate = purchaseDate,
                documentClassification = classification,
                freightText = freightText,
                purchaseDiscountText = purchaseDiscountText,
                otherAdjustmentsText = otherAdjustmentsText,
                printedBillTotalText = printedBillTotalText,
                amountPaidText = amountPaidText,
                paymentMode = paymentMode,
                lines = lines,
                humanConfirmedChecked = false,
                duplicateOverrideReason = duplicateOverrideReason,
                error = null,
            )
        }
    }

    private fun extractedLinesToDrafts(
        extracted: ExtractedInvoiceJson?,
        classification: String,
    ): List<ExtractedReviewLineDraft> = extracted?.lines.orEmpty().map { l ->
        ExtractedReviewLineDraft(
            sourceLineNumber = l.lineNumber,
            rawDescription = l.rawDescription.orEmpty(),
            productId = l.matchedProductId.orEmpty(),
            productName = l.matchedProductName.orEmpty(),
            productVariantId = l.matchedProductVariantId,
            variantName = l.matchedVariantName,
            matchStatus = l.matchStatus,
            matchConfidencePercent = l.matchConfidencePercent,
            originallyUncertain = l.isUncertain,
            uncertainMatchAcknowledged = !l.isUncertain,
            qtyText = l.qty?.stripTrailingZeros()?.toPlainString() ?: "1",
            unit = l.unit ?: "pcs",
            purchaseRateText = l.purchaseRate?.toPlainString() ?: "0",
            lineDiscountText = l.lineDiscount?.toPlainString() ?: "0",
            hsnCode = l.hsnCode.orEmpty(),
            gstRateText = l.gstRate?.stripTrailingZeros()?.toPlainString() ?: "0",
            isTaxCreditable = l.isTaxCreditable ?: (classification != PurchaseDocumentClassifications.UNBILLED),
            mrpText = l.mrp?.toPlainString().orEmpty(),
        )
    }.ifEmpty {
        listOf(ExtractedReviewLineDraft(matchStatus = "UNMATCHED", originallyUncertain = true))
    }

    fun updateHeader(transform: (InvoiceExtractionUiState) -> InvoiceExtractionUiState) {
        _uiState.update { transform(it).copy(error = null) }
    }

    fun addLine() {
        _uiState.update {
            it.copy(
                lines = it.lines + ExtractedReviewLineDraft(matchStatus = "UNMATCHED", originallyUncertain = false, uncertainMatchAcknowledged = true),
                error = null,
            )
        }
    }

    fun removeLine(localId: String) {
        _uiState.update { state ->
            if (state.lines.size <= 1) state else state.copy(lines = state.lines.filterNot { it.localId == localId })
        }
    }

    fun updateLine(localId: String, transform: (ExtractedReviewLineDraft) -> ExtractedReviewLineDraft) {
        _uiState.update { state ->
            state.copy(
                lines = state.lines.map { if (it.localId == localId) transform(it) else it },
                error = null,
            )
        }
    }

    fun assignProductToLine(localId: String, product: ProductCacheEntity) {
        updateLine(localId) { line ->
            val changed = line.productId != product.id
            line.copy(
                isNewProduct = false,
                productId = product.id,
                productName = product.name,
                productVariantId = null,
                variantName = null,
                hsnCode = line.hsnCode.ifBlank { product.hsnCode.orEmpty() },
                gstRateText = if (line.gstRateText == "0" || line.gstRateText.isBlank()) {
                    product.gstRate.stripTrailingZeros().toPlainString()
                } else {
                    line.gstRateText
                },
                unit = line.unit.ifBlank { product.unitOfMeasure },
                purchaseRateText = if (line.purchaseRateText == "0" || line.purchaseRateText.isBlank()) {
                    product.purchasePrice.toPlainString()
                } else {
                    line.purchaseRateText
                },
                uncertainMatchAcknowledged = if (changed) true else line.uncertainMatchAcknowledged,
            )
        }
    }

    fun toggleNewProductForLine(localId: String, enabled: Boolean) {
        updateLine(localId) { line ->
            if (enabled) {
                line.copy(
                    isNewProduct = true,
                    newProductName = line.newProductName.ifBlank { line.rawDescription },
                    uncertainMatchAcknowledged = true,
                )
            } else {
                line.copy(isNewProduct = false)
            }
        }
    }

    fun saveReview() {
        val state = _uiState.value
        val draft = state.activeDraft ?: return
        if (state.isSubmitting) return

        val missingNewName = state.lines.firstOrNull { it.isNewProduct && it.newProductName.isBlank() }
        if (missingNewName != null) {
            _uiState.update {
                it.copy(error = ApiError("invalid_inline_product", "Enter a product name for every new product line before saving review."))
            }
            return
        }
        val missingLine = state.lines.firstOrNull { !it.isNewProduct && it.productId.isBlank() }
        if (missingLine != null) {
            _uiState.update {
                it.copy(error = ApiError("invalid_product_id", "Match every line to a product or toggle New product before saving review."))
            }
            return
        }
        val unackLine = state.lines.firstOrNull { !it.isNewProduct && it.originallyUncertain && !it.uncertainMatchAcknowledged }
        if (unackLine != null) {
            _uiState.update {
                it.copy(error = ApiError("extraction_uncertain_match_unacknowledged", "Acknowledge or re-match every uncertain line before saving review."))
            }
            return
        }

        val lineInputs = state.lines.mapNotNull { l ->
            val qty = parseStrictDecimal(l.qtyText)?.takeIf { it > BigDecimal.ZERO } ?: return@mapNotNull null
            val rate = parseStrictDecimal(l.purchaseRateText) ?: return@mapNotNull null
            val discount = parseStrictDecimal(l.lineDiscountText, allowBlankAsZero = true) ?: return@mapNotNull null
            val gst = parseStrictDecimal(l.gstRateText, allowBlankAsZero = true)
                ?.takeIf { it <= BigDecimal("100") }
                ?: return@mapNotNull null
            val mrp = if (l.isNewProduct) {
                l.mrpText.trim().takeIf { it.isNotEmpty() }?.let { raw ->
                    parseStrictDecimal(raw)?.takeIf { it > BigDecimal.ZERO } ?: return@mapNotNull null
                }
            } else {
                null
            }
            val newProductInput = if (l.isNewProduct) {
                val rawSellPrice = l.newProductSellPriceText.trim()
                if (rawSellPrice.isEmpty()) {
                    _uiState.update {
                        it.copy(
                            error = ApiError(
                                "invalid_inline_product",
                                "Enter a valid sell price for every new product line before saving review.",
                            ),
                        )
                    }
                    return
                }
                val sellPrice = parseStrictDecimal(rawSellPrice) ?: run {
                    _uiState.update {
                        it.copy(
                            error = ApiError(
                                "invalid_inline_product",
                                "Enter a valid non-negative sell price for every new product line before saving review.",
                            ),
                        )
                    }
                    return
                }
                val exchangePrice = l.newProductExchangePriceText.trim().takeIf { it.isNotEmpty() }?.let {
                    parseStrictDecimal(it) ?: return@mapNotNull null
                }
                ReviewedInvoiceLineInputNewProduct(
                    name = l.newProductName.trim(),
                    category = l.newProductCategory.trim().takeIf { it.isNotEmpty() },
                    sellPrice = sellPrice,
                    mrp = mrp,
                    exchangePrice = exchangePrice,
                    gstRate = gst,
                    isTaxable = gst > BigDecimal.ZERO,
                    hsnCode = l.hsnCode.trim().takeIf { it.isNotEmpty() },
                    barcode = l.newProductBarcode.trim().takeIf { it.isNotEmpty() },
                    unitOfMeasure = l.unit.trim().takeIf { it.isNotEmpty() },
                    allowDecimalQty = qty.stripTrailingZeros().scale() > 0,
                    isSerialized = false,
                )
            } else {
                null
            }
            buildReviewedInvoiceLineInput(
                productId = if (l.isNewProduct) null else l.productId,
                productVariantId = if (l.isNewProduct) null else l.productVariantId,
                qty = qty,
                purchaseRate = rate,
                lineDiscount = discount,
                hsnCode = l.hsnCode,
                gstRate = gst,
                isTaxCreditable = l.isTaxCreditable,
                unit = l.unit,
                sourceLineNumber = l.sourceLineNumber,
                uncertainMatchAcknowledged = l.uncertainMatchAcknowledged,
                newProduct = newProductInput,
            )
        }
        if (lineInputs.size != state.lines.size) {
            _uiState.update { it.copy(error = ApiError("invalid_number", "Check quantity, rate, discount, MRP, and GST values.")) }
            return
        }

        val amountPaid = parseStrictDecimal(state.amountPaidText, allowBlankAsZero = true)
            ?.setScale(2, RoundingMode.HALF_UP)
            ?: run {
                _uiState.update { it.copy(error = ApiError("invalid_number", "Enter a valid non-negative amount paid.")) }
                return
            }
        val freight = parseStrictDecimal(state.freightText, allowBlankAsZero = true)
            ?: run {
                _uiState.update { it.copy(error = ApiError("invalid_number", "Enter a valid non-negative freight amount.")) }
                return
            }
        val purchaseDiscount = parseStrictDecimal(state.purchaseDiscountText, allowBlankAsZero = true)
            ?: run {
                _uiState.update { it.copy(error = ApiError("invalid_number", "Enter a valid non-negative purchase discount.")) }
                return
            }
        val otherAdjustments = parseStrictDecimal(state.otherAdjustmentsText, allowBlankAsZero = true, allowNegative = true)
            ?: run {
                _uiState.update { it.copy(error = ApiError("invalid_number", "Enter a valid round-off / packing adjustment.")) }
                return
            }
        val printedBillTotal = state.printedBillTotalText.trim().takeIf { it.isNotEmpty() }?.let { raw ->
            parseStrictDecimal(raw) ?: run {
                _uiState.update { it.copy(error = ApiError("invalid_number", "Enter a valid non-negative printed bill total.")) }
                return
            }
        }
        val effectiveMode = if (amountPaid > BigDecimal.ZERO && state.paymentMode == SupplierPaymentModes.CREDIT) {
            SupplierPaymentModes.CASH
        } else if (amountPaid == BigDecimal.ZERO) {
            SupplierPaymentModes.CREDIT
        } else {
            state.paymentMode
        }

        val reviewedPayload = ReviewedInvoicePayload(
            purchaseDate = state.purchaseDate.trim(),
            lines = lineInputs,
            supplierId = state.supplierId,
            supplierName = state.supplierName.trim().takeIf { it.isNotEmpty() },
            supplierPhone = state.supplierPhone.trim().takeIf { it.isNotEmpty() },
            supplierGstin = state.supplierGstin.trim().takeIf { it.isNotEmpty() },
            supplierInvoiceNo = state.supplierInvoiceNo.trim().takeIf { it.isNotEmpty() },
            documentClassification = state.documentClassification,
            freight = freight,
            purchaseDiscount = purchaseDiscount,
            otherAdjustments = otherAdjustments,
            printedBillTotal = printedBillTotal,
            amountPaid = amountPaid,
            paymentMode = effectiveMode,
            duplicateOverrideReason = state.duplicateOverrideReason.trim().takeIf { it.isNotEmpty() },
        )

        val draftId = draft.id ?: return
        val draftRowVersion = draft.rowVersion ?: 0
        val gen = sessionVault.currentGeneration()
        val reviewJson = MuhaasibJson.instance.encodeToString(ReviewedInvoicePayload.serializer(), reviewedPayload)
        val reviewKeyEntry = resolveIdempotencyKey(
            current = saveReviewIdempotencyKey,
            fingerprint = sha256Hex("$draftId|$draftRowVersion|$reviewJson"),
        )
        saveReviewIdempotencyKey = reviewKeyEntry
        viewModelScope.launch {
            _uiState.update { it.copy(isSubmitting = true, error = null) }
            when (
                val res = extractionRepo.reviewDraft(
                    draftId = draftId,
                    expectedRowVersion = draftRowVersion,
                    reviewed = reviewedPayload,
                    idempotencyKey = reviewKeyEntry.key,
                    expectedGeneration = gen,
                )
            ) {
                is AppResult.Success -> {
                    saveReviewIdempotencyKey = null
                    confirmPostIdempotencyKey = null
                    _uiState.update {
                        it.copy(
                            isSubmitting = false,
                            activeDraft = res.value,
                            step = InvoiceExtractionStep.CONFIRM_AND_POST,
                            humanConfirmedChecked = false,
                            error = null,
                        )
                    }
                    _events.tryEmit(InvoiceExtractionEvent.REVIEW_SAVED)
                    loadDrafts()
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(isSubmitting = false, error = res.error)
                }
            }
        }
    }

    fun confirmAndPost() {
        val state = _uiState.value
        val draft = state.activeDraft ?: return
        val total = draft.computedTotalAmount ?: return
        if (state.isSubmitting) return

        val draftId = draft.id ?: return
        val draftRowVersion = draft.rowVersion ?: 0
        val draftLineCount = draft.lineCount ?: 0
        val gen = sessionVault.currentGeneration()
        val confirmFp = sha256Hex(
            "$draftId|$draftRowVersion|$draftLineCount|${total.toPlainString()}|" +
                "${state.duplicateOverrideReason.trim()}|${state.humanConfirmedChecked}|${draft.branchId.orEmpty()}",
        )
        val confirmKeyEntry = resolveIdempotencyKey(confirmPostIdempotencyKey, confirmFp)
        confirmPostIdempotencyKey = confirmKeyEntry
        viewModelScope.launch {
            _uiState.update { it.copy(isSubmitting = true, error = null) }
            when (
                val res = extractionRepo.confirmAndPost(
                    draftId = draftId,
                    humanConfirmed = state.humanConfirmedChecked,
                    expectedRowVersion = draftRowVersion,
                    confirmedLineCount = draftLineCount,
                    confirmedTotalAmount = total,
                    duplicateOverrideReason = state.duplicateOverrideReason,
                    branchId = draft.branchId,
                    idempotencyKey = confirmKeyEntry.key,
                    expectedGeneration = gen,
                )
            ) {
                is AppResult.Success -> {
                    confirmPostIdempotencyKey = null
                    saveReviewIdempotencyKey = null
                    rejectDraftIdempotencyKey = null
                    catalogueRepo.syncProducts()
                    draft.branchId?.takeIf { it.isNotBlank() }?.let { branch ->
                        catalogueRepo.syncBranchInventory(branch)
                        barcodeRepo.syncAllBarcodes(branch)
                    }
                    _uiState.update {
                        it.copy(
                            isSubmitting = false,
                            isSheetOpen = false,
                            activeDraft = null,
                            humanConfirmedChecked = false,
                            error = null,
                        )
                    }
                    _events.tryEmit(InvoiceExtractionEvent.POSTED)
                    loadDrafts()
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(isSubmitting = false, error = res.error)
                }
            }
        }
    }

    fun openRejectDialog() {
        _uiState.update { it.copy(showRejectDialog = true, rejectReasonText = "", error = null) }
    }

    fun dismissRejectDialog() {
        _uiState.update { it.copy(showRejectDialog = false, rejectReasonText = "") }
    }

    fun updateRejectReason(reason: String) {
        _uiState.update { it.copy(rejectReasonText = reason) }
    }

    fun confirmReject() {
        val state = _uiState.value
        val draft = state.activeDraft ?: return
        val draftId = draft.id ?: return
        val gen = sessionVault.currentGeneration()
        val rejectKeyEntry = resolveIdempotencyKey(
            current = rejectDraftIdempotencyKey,
            fingerprint = sha256Hex("$draftId|${draft.rowVersion ?: ""}|${state.rejectReasonText.trim()}"),
        )
        rejectDraftIdempotencyKey = rejectKeyEntry
        viewModelScope.launch {
            _uiState.update { it.copy(isSubmitting = true, error = null) }
            when (
                val res = extractionRepo.rejectDraft(
                    draftId = draftId,
                    reason = state.rejectReasonText,
                    expectedRowVersion = draft.rowVersion,
                    idempotencyKey = rejectKeyEntry.key,
                    expectedGeneration = gen,
                )
            ) {
                is AppResult.Success -> {
                    rejectDraftIdempotencyKey = null
                    saveReviewIdempotencyKey = null
                    confirmPostIdempotencyKey = null
                    _uiState.update {
                        it.copy(
                            isSubmitting = false,
                            showRejectDialog = false,
                            activeDraft = null,
                            step = InvoiceExtractionStep.CAPTURE_OR_DRAFTS,
                            error = null,
                        )
                    }
                    _events.tryEmit(InvoiceExtractionEvent.REJECTED)
                    loadDrafts()
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(isSubmitting = false, error = res.error)
                }
            }
        }
    }

    fun dismissError() {
        _uiState.update { it.copy(error = null) }
    }

    fun reportError(error: ApiError) {
        _uiState.update { it.copy(error = error) }
    }

    private suspend fun safeObserveProductsFirst(): List<ProductCacheEntity> = try {
        catalogueRepo.observeProducts("").first()
    } catch (ce: CancellationException) {
        throw ce
    } catch (_: Exception) {
        emptyList()
    }

    private suspend fun buildCatalogueCandidates(gen: Long): List<OcrCatalogueItem> {
        val products = safeObserveProductsFirst()
        val barcodesByProduct = mutableMapOf<String, MutableList<String>>()
        if (networkMonitor.isOnline.value) {
            when (val bcRes = suppliersRepo.listAllProductBarcodes(expectedGeneration = gen)) {
                is AppResult.Success -> {
                    bcRes.value.forEach { bc ->
                        val pid = bc.productId
                        val code = bc.barcode
                        if (!pid.isNullOrBlank() && !code.isNullOrBlank()) {
                            barcodesByProduct.getOrPut(pid) { mutableListOf() }.add(code)
                        }
                    }
                }
                is AppResult.Failure -> Unit
            }
        }
        return products.map { p ->
            OcrCatalogueItem(
                productId = p.id,
                productName = p.name,
                barcodes = barcodesByProduct[p.id].orEmpty(),
                hsnCode = p.hsnCode,
                gstRate = p.gstRate,
                purchasePrice = p.purchasePrice,
                unitOfMeasure = p.unitOfMeasure,
            )
        }
    }

    private fun toReviewLine(l: com.muhaasib.app.ocr.OcrExtractedLine): ExtractedReviewLineDraft =
        ExtractedReviewLineDraft(
            sourceLineNumber = l.lineNumber,
            rawDescription = l.rawDescription,
            productId = l.matchedProductId.orEmpty(),
            productName = l.matchedProductName.orEmpty(),
            productVariantId = l.matchedProductVariantId,
            variantName = l.matchedVariantName,
            matchStatus = l.matchStatus,
            matchConfidencePercent = l.matchConfidencePercent,
            originallyUncertain = l.isUncertain,
            uncertainMatchAcknowledged = !l.isUncertain,
            qtyText = l.qty?.stripTrailingZeros()?.toPlainString() ?: "1",
            unit = l.unit ?: "pcs",
            purchaseRateText = l.purchaseRate?.toPlainString() ?: "0",
            lineDiscountText = l.lineDiscount?.toPlainString() ?: "0",
            hsnCode = l.hsnCode.orEmpty(),
            gstRateText = l.gstRate?.stripTrailingZeros()?.toPlainString() ?: "0",
            isTaxCreditable = l.isTaxCreditable,
            mrpText = l.mrp?.toPlainString().orEmpty(),
        )

    private fun parseStrictDecimal(
        raw: String,
        allowBlankAsZero: Boolean = false,
        allowNegative: Boolean = false,
    ): BigDecimal? {
        val trimmed = raw.trim()
        if (trimmed.isEmpty()) return if (allowBlankAsZero) BigDecimal.ZERO else null
        val parsed = trimmed.toBigDecimalOrNull() ?: return null
        if (!allowNegative && parsed < BigDecimal.ZERO) return null
        return parsed
    }

    private fun resolveIdempotencyKey(
        current: IdempotentActionKey?,
        fingerprint: String,
    ): IdempotentActionKey =
        if (current != null && current.fingerprint == fingerprint) {
            current
        } else {
            IdempotentActionKey(fingerprint = fingerprint, key = UUID.randomUUID().toString())
        }

    private fun sha256Hex(value: String): String {
        val digest = MessageDigest.getInstance("SHA-256")
            .digest(value.toByteArray(Charsets.UTF_8))
        return digest.joinToString("") { "%02x".format(it) }
    }

    private fun sha256BytesHex(bytes: ByteArray, meta: String): String {
        val digest = MessageDigest.getInstance("SHA-256")
        digest.update(bytes)
        digest.update(0)
        digest.update(meta.toByteArray(Charsets.UTF_8))
        return digest.digest().joinToString("") { "%02x".format(it) }
    }

    private fun todayIso(): String =
        Instant.ofEpochMilli(clockProvider.nowEpochMs())
            .atZone(ZoneId.of("Asia/Kolkata"))
            .toLocalDate()
            .toString()
}
