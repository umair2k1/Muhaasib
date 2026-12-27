package com.muhaasib.app.data.repository

import com.muhaasib.app.api.generated.models.ConfirmPurchaseExtractionDraftBody
import com.muhaasib.app.api.generated.models.ConfirmPurchaseExtractionDraftResult
import com.muhaasib.app.api.generated.models.InvoiceOcrStatusDto
import com.muhaasib.app.api.generated.models.PagedResultOfPurchaseExtractionDraftSummaryDto
import com.muhaasib.app.api.generated.models.PurchaseExtractionDraftDto
import com.muhaasib.app.api.generated.models.RejectPurchaseExtractionDraftBody
import com.muhaasib.app.api.generated.models.ReviewPurchaseExtractionDraftBody
import com.muhaasib.app.api.generated.models.ReviewedInvoiceLineInput
import com.muhaasib.app.api.generated.models.ReviewedInvoiceLineInputNewProduct
import com.muhaasib.app.api.generated.models.ReviewedInvoicePayload
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.MuhaasibJson
import com.muhaasib.app.core.network.safeApiCall
import com.muhaasib.app.di.IoDispatcher
import com.muhaasib.app.ocr.OcrExtractionResult
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.Contextual
import kotlinx.serialization.Serializable
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.MultipartBody
import okhttp3.RequestBody.Companion.toRequestBody
import java.math.BigDecimal
import java.util.UUID
import javax.inject.Inject
import javax.inject.Singleton

object ExtractionDraftStatuses {
    const val DRAFT_PENDING_REVIEW = "DRAFT_PENDING_REVIEW"
    const val REVIEWED_AWAITING_CONFIRMATION = "REVIEWED_AWAITING_CONFIRMATION"
    const val CONFIRMED_POSTED = "CONFIRMED_POSTED"
    const val REJECTED = "REJECTED"
}

@Serializable
data class ExtractedInvoiceLineJson(
    val lineNumber: Int,
    val rawDescription: String? = null,
    val matchedProductId: String? = null,
    val matchedProductVariantId: String? = null,
    val matchedProductName: String? = null,
    val matchedVariantName: String? = null,
    val matchStatus: String,
    val matchConfidencePercent: Int,
    val isUncertain: Boolean,
    @Contextual val qty: BigDecimal? = null,
    @Contextual val purchaseRate: BigDecimal? = null,
    @Contextual val lineDiscount: BigDecimal? = null,
    val hsnCode: String? = null,
    @Contextual val gstRate: BigDecimal? = null,
    val unit: String? = null,
    @Contextual val mrp: BigDecimal? = null,
    val isTaxCreditable: Boolean? = null,
)

@Serializable
data class ExtractedInvoiceJson(
    val supplierName: String? = null,
    val supplierGstin: String? = null,
    val supplierPhone: String? = null,
    val supplierInvoiceNo: String? = null,
    val purchaseDate: String? = null,
    val documentClassification: String? = null,
    @Contextual val freight: BigDecimal? = null,
    @Contextual val purchaseDiscount: BigDecimal? = null,
    @Contextual val nonCreditableTax: BigDecimal? = null,
    @Contextual val otherAdjustments: BigDecimal? = null,
    @Contextual val printedBillTotal: BigDecimal? = null,
    val lines: List<ExtractedInvoiceLineJson> = emptyList(),
    val templateId: String? = null,
    val mathVerified: Boolean = false,
    @Contextual val mathDiscrepancy: BigDecimal? = null,
    val usedAiFallback: Boolean = false,
    val aiFallbackNote: String? = null,
)

@Serializable
data class CreateDraftPayloadJson(
    val extractionSource: String,
    val extractionEngine: String,
    val extractionEngineVersion: String? = null,
    val onDeviceProcessed: Boolean,
    val rawOcrText: String? = null,
    val extracted: ExtractedInvoiceJson,
)

@Singleton
class InvoiceExtractionRepository @Inject constructor(
    private val apiProvider: MuhaasibApiProvider,
    @IoDispatcher private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) {
    /**
     * Checks whether the optional §21 OCR module is active on the backend.
     * Returns `enabled = false` gracefully if the backend module is disabled or removed (404).
     */
    suspend fun getStatus(expectedGeneration: Long? = null): Boolean = withContext(ioDispatcher) {
        when (
            val res = safeApiCall {
                apiProvider.invoiceExtractionDraftsApi(expectedGeneration = expectedGeneration)
                    .invoiceExtractionDraftsGetStatus()
            }
        ) {
            is AppResult.Success -> res.value.enabled == true
            is AppResult.Failure -> false
        }
    }

    suspend fun getStatusDto(expectedGeneration: Long? = null): AppResult<InvoiceOcrStatusDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.invoiceExtractionDraftsApi(expectedGeneration = expectedGeneration)
                .invoiceExtractionDraftsGetStatus()
        }
    }

    suspend fun listDrafts(
        branchId: String? = null,
        status: String? = null,
        page: Int = 1,
        pageSize: Int = 50,
        expectedGeneration: Long? = null,
    ): AppResult<PagedResultOfPurchaseExtractionDraftSummaryDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.invoiceExtractionDraftsApi(expectedGeneration = expectedGeneration, branchId = branchId)
                .invoiceExtractionDraftsListDrafts(
                    branchId = branchId,
                    status = status,
                    page = page,
                    pageSize = pageSize,
                )
        }
    }

    suspend fun getDraftById(
        draftId: String,
        expectedGeneration: Long? = null,
    ): AppResult<PurchaseExtractionDraftDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.invoiceExtractionDraftsApi(expectedGeneration = expectedGeneration)
                .invoiceExtractionDraftsGetDraftById(id = draftId)
        }
    }

    suspend fun createDraftFromOcr(
        branchId: String,
        fileName: String,
        contentType: String,
        fileBytes: ByteArray,
        extraction: OcrExtractionResult,
        idempotencyKey: String = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
    ): AppResult<PurchaseExtractionDraftDto> = withContext(ioDispatcher) {
        val canonicalType = contentType.trim().lowercase()
        val validationError = ExpenseAttachmentValidator.validate(fileBytes, canonicalType)
        if (validationError != null) {
            return@withContext AppResult.Failure(validationError)
        }
        val safeName = ExpenseAttachmentValidator.sanitizeFileName(fileName, canonicalType)
        val payload = CreateDraftPayloadJson(
            extractionSource = "ON_DEVICE_OCR",
            extractionEngine = extraction.engineName,
            extractionEngineVersion = extraction.engineVersion,
            onDeviceProcessed = true,
            rawOcrText = extraction.rawOcrText,
            extracted = ExtractedInvoiceJson(
                supplierName = extraction.supplierName,
                supplierGstin = extraction.supplierGstin,
                supplierPhone = extraction.supplierPhone,
                supplierInvoiceNo = extraction.supplierInvoiceNo,
                purchaseDate = extraction.purchaseDateIso,
                documentClassification = extraction.documentClassification,
                freight = extraction.freight,
                purchaseDiscount = extraction.purchaseDiscount,
                otherAdjustments = extraction.otherAdjustments,
                printedBillTotal = extraction.printedBillTotal,
                templateId = extraction.templateId,
                mathVerified = extraction.mathVerified,
                mathDiscrepancy = extraction.mathDiscrepancy,
                usedAiFallback = extraction.usedAiFallback,
                aiFallbackNote = extraction.aiFallbackNote,
                lines = extraction.lines.map { l ->
                    ExtractedInvoiceLineJson(
                        lineNumber = l.lineNumber,
                        rawDescription = l.rawDescription,
                        matchedProductId = l.matchedProductId,
                        matchedProductVariantId = l.matchedProductVariantId,
                        matchedProductName = l.matchedProductName,
                        matchedVariantName = l.matchedVariantName,
                        matchStatus = l.matchStatus,
                        matchConfidencePercent = l.matchConfidencePercent,
                        isUncertain = l.isUncertain,
                        qty = l.qty,
                        purchaseRate = l.purchaseRate,
                        lineDiscount = l.lineDiscount,
                        hsnCode = l.hsnCode,
                        gstRate = l.gstRate,
                        unit = l.unit,
                        mrp = l.mrp,
                        isTaxCreditable = l.isTaxCreditable,
                    )
                },
            ),
        )
        val payloadJson = MuhaasibJson.instance.encodeToString(CreateDraftPayloadJson.serializer(), payload)
        val filePart = MultipartBody.Part.createFormData(
            name = "file",
            filename = safeName,
            body = fileBytes.toRequestBody(canonicalType.toMediaType()),
        )
        safeApiCall {
            apiProvider.invoiceExtractionDraftsApi(expectedGeneration = expectedGeneration, branchId = branchId)
                .invoiceExtractionDraftsCreateDraft(
                    idempotencyKey = idempotencyKey,
                    file = filePart,
                    payloadJson = payloadJson,
                )
        }
    }

    suspend fun reviewDraft(
        draftId: String,
        expectedRowVersion: Int,
        reviewed: ReviewedInvoicePayload,
        idempotencyKey: String = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
    ): AppResult<PurchaseExtractionDraftDto> = withContext(ioDispatcher) {
        if (reviewed.lines.orEmpty().isEmpty()) {
            return@withContext AppResult.Failure(
                ApiError("purchase_lines_required", "Add at least one matched product line before saving review."),
            )
        }
        safeApiCall {
            apiProvider.invoiceExtractionDraftsApi(expectedGeneration = expectedGeneration, pinBranchHeader = true)
                .invoiceExtractionDraftsReviewDraft(
                    id = draftId,
                    reviewPurchaseExtractionDraftBody = ReviewPurchaseExtractionDraftBody(
                        expectedRowVersion = expectedRowVersion,
                        reviewed = reviewed,
                    ),
                    idempotencyKey = idempotencyKey,
                )
        }
    }

    suspend fun confirmAndPost(
        draftId: String,
        humanConfirmed: Boolean,
        expectedRowVersion: Int,
        confirmedLineCount: Int,
        confirmedTotalAmount: BigDecimal,
        duplicateOverrideReason: String? = null,
        branchId: String? = null,
        idempotencyKey: String = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
    ): AppResult<ConfirmPurchaseExtractionDraftResult> = withContext(ioDispatcher) {
        if (!humanConfirmed) {
            return@withContext AppResult.Failure(
                ApiError(
                    "extraction_human_confirmation_required",
                    "Confirm that you reviewed the extracted invoice before posting.",
                ),
            )
        }
        safeApiCall {
            apiProvider.invoiceExtractionDraftsApi(expectedGeneration = expectedGeneration, branchId = branchId)
                .invoiceExtractionDraftsConfirmAndPost(
                    id = draftId,
                    confirmPurchaseExtractionDraftBody = ConfirmPurchaseExtractionDraftBody(
                        humanConfirmed = true,
                        expectedRowVersion = expectedRowVersion,
                        confirmedLineCount = confirmedLineCount,
                        confirmedTotalAmount = confirmedTotalAmount,
                        duplicateOverrideReason = duplicateOverrideReason?.trim()?.takeIf { it.isNotEmpty() },
                    ),
                    idempotencyKey = idempotencyKey,
                )
        }
    }

    suspend fun rejectDraft(
        draftId: String,
        reason: String,
        expectedRowVersion: Int? = null,
        idempotencyKey: String = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
    ): AppResult<PurchaseExtractionDraftDto> = withContext(ioDispatcher) {
        val cleanReason = reason.trim()
        if (cleanReason.isEmpty()) {
            return@withContext AppResult.Failure(
                ApiError("extraction_rejection_reason_required", "Provide a reason to discard this draft."),
            )
        }
        safeApiCall {
            apiProvider.invoiceExtractionDraftsApi(expectedGeneration = expectedGeneration, pinBranchHeader = true)
                .invoiceExtractionDraftsRejectDraft(
                    id = draftId,
                    rejectPurchaseExtractionDraftBody = RejectPurchaseExtractionDraftBody(
                        reason = cleanReason,
                        expectedRowVersion = expectedRowVersion,
                    ),
                    idempotencyKey = idempotencyKey,
                )
        }
    }
}

fun buildReviewedInvoiceLineInput(
    productId: String? = null,
    qty: BigDecimal,
    purchaseRate: BigDecimal,
    productVariantId: String? = null,
    lineDiscount: BigDecimal = BigDecimal.ZERO,
    hsnCode: String? = null,
    gstRate: BigDecimal = BigDecimal.ZERO,
    isTaxCreditable: Boolean = true,
    unit: String? = null,
    sourceLineNumber: Int? = null,
    uncertainMatchAcknowledged: Boolean = false,
    newProduct: ReviewedInvoiceLineInputNewProduct? = null,
): ReviewedInvoiceLineInput = ReviewedInvoiceLineInput(
    productId = if (newProduct != null) null else productId?.takeIf { it.isNotBlank() },
    qty = qty,
    purchaseRate = purchaseRate,
    productVariantId = if (newProduct != null) null else productVariantId?.takeIf { it.isNotBlank() },
    lineDiscount = lineDiscount,
    hsnCode = hsnCode?.trim()?.takeIf { it.isNotEmpty() },
    gstRate = gstRate,
    isTaxCreditable = isTaxCreditable,
    unit = unit?.trim()?.takeIf { it.isNotEmpty() },
    sourceLineNumber = sourceLineNumber,
    uncertainMatchAcknowledged = uncertainMatchAcknowledged,
    newProduct = newProduct,
)
