package com.muhaasib.app.data.repository

import com.muhaasib.app.api.generated.models.ApprovalRequestDto
import com.muhaasib.app.api.generated.models.CreateApprovalBody
import com.muhaasib.app.api.generated.models.CreateExpenseCategoryCommand
import com.muhaasib.app.api.generated.models.CreateExpenseCommand
import com.muhaasib.app.api.generated.models.DocumentAttachmentDto
import com.muhaasib.app.api.generated.models.ExpenseCategoryDto
import com.muhaasib.app.api.generated.models.FinancialAccountDto
import com.muhaasib.app.api.generated.models.PagedResultOfApprovalRequestDto
import com.muhaasib.app.api.generated.models.UpdateExpenseCategoryBody
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.ApiProblemParser
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.MuhaasibJson
import com.muhaasib.app.core.network.safeApiCall
import com.muhaasib.app.di.IoDispatcher
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.Contextual
import kotlinx.serialization.Serializable
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.MultipartBody
import okhttp3.RequestBody.Companion.toRequestBody
import okhttp3.ResponseBody
import retrofit2.Response
import java.math.BigDecimal
import java.time.OffsetDateTime
import java.util.UUID
import javax.inject.Inject
import javax.inject.Singleton

/**
 * Canonical payment modes aligned with `Muhaasib.Domain.FinanceOps.ExpensePaymentMode`.
 */
object ExpensePaymentModes {
    const val CASH = "Cash"
    const val UPI = "UPI"
    const val BANK_TRANSFER = "BankTransfer"
    const val CHEQUE = "Cheque"

    val all: List<String> = listOf(CASH, UPI, BANK_TRANSFER, CHEQUE)

    /**
     * Mirrors `CashHelper.ValidateOptionalPaymentAccountAsync` so users only see
     * active transferable accounts compatible with the selected payment mode and branch.
     */
    fun isAccountCompatible(account: FinancialAccountDto, paymentMode: String, branchId: String?): Boolean {
        if (account.isActive != true) return false
        val type = account.accountType?.trim().orEmpty()
        if (type !in CashAccountTypes.transferable) return false
        val acctBranch = account.branchId?.trim()?.takeIf { it.isNotEmpty() }
        val targetBranch = branchId?.trim()?.takeIf { it.isNotEmpty() }
        if (acctBranch != null && targetBranch != null && acctBranch != targetBranch) return false

        return when (paymentMode.trim()) {
            CASH -> type == CashAccountTypes.SHOP_CASH
            UPI -> type == CashAccountTypes.UPI ||
                type == CashAccountTypes.BANK ||
                type == CashAccountTypes.PENDING_VERIFICATION_CLEARING
            BANK_TRANSFER, CHEQUE -> type == CashAccountTypes.BANK
            else -> false
        }
    }
}

@Serializable
data class ExpenseDto(
    val id: String,
    val branchId: String? = null,
    val description: String = "",
    @Contextual val amount: BigDecimal = BigDecimal.ZERO,
    val category: String = "",
    val expenseDate: String = "",
    val notes: String? = null,
    val createdBy: String? = null,
    @Contextual val createdAt: OffsetDateTime? = null,
    val categoryId: String? = null,
    val paymentMode: String = ExpensePaymentModes.CASH,
    val paymentAccountId: String? = null,
    val approvalRequestId: String? = null,
)

@Serializable
data class ExpensePagedResultDto(
    val items: List<ExpenseDto> = emptyList(),
    val totalCount: Int = 0,
    val page: Int = 1,
    val pageSize: Int = 50,
)

@Serializable
data class MonthlyExpenseTotalDto(
    val year: Int = 0,
    val month: Int = 0,
    @Contextual val totalAmount: BigDecimal = BigDecimal.ZERO,
)

@Serializable
private data class CreatedExpenseIdResponse(
    val id: String? = null,
)

@Serializable
data class ExpenseApprovalMetadata(
    val description: String? = null,
    val category: String? = null,
    val categoryId: String? = null,
    val expenseDate: String? = null,
    val paymentMode: String? = null,
    val paymentAccountId: String? = null,
    val notes: String? = null,
) {
    fun toJson(): String = MuhaasibJson.instance.encodeToString(serializer(), this)

    companion object {
        fun parseOrNull(raw: String?): ExpenseApprovalMetadata? {
            val trimmed = raw?.trim().orEmpty()
            if (trimmed.isEmpty()) return null
            return runCatching {
                MuhaasibJson.instance.decodeFromString(serializer(), trimmed)
            }.getOrNull()
        }
    }
}

/**
 * Client-side receipt validation mirroring `Muhaasib.Domain.Documents.DocumentFileValidator`.
 */
object ExpenseAttachmentValidator {
    const val MAX_SIZE_BYTES: Long = 10L * 1024L * 1024L

    val allowedMimeTypes: List<String> = listOf(
        "image/jpeg",
        "image/png",
        "image/webp",
        "application/pdf",
    )

    private val pngSig = byteArrayOf(0x89.toByte(), 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A)
    private val jpegSig = byteArrayOf(0xFF.toByte(), 0xD8.toByte(), 0xFF.toByte())
    private val pdfSig = byteArrayOf(0x25, 0x50, 0x44, 0x46, 0x2D)
    private val riffSig = byteArrayOf(0x52, 0x49, 0x46, 0x46)
    private val webpSig = byteArrayOf(0x57, 0x45, 0x42, 0x50)

    fun validate(bytes: ByteArray, declaredContentType: String?): ApiError? {
        if (bytes.isEmpty()) {
            return ApiError(
                code = "attachment_empty",
                message = "Attachment file cannot be empty.",
            )
        }
        if (bytes.size.toLong() > MAX_SIZE_BYTES) {
            return ApiError(
                code = "attachment_too_large",
                message = "Attachment exceeds maximum allowed size of 10 MB.",
            )
        }
        val canonicalType = declaredContentType?.trim()?.lowercase(java.util.Locale.ROOT).orEmpty()
        if (canonicalType !in allowedMimeTypes) {
            return ApiError(
                code = "attachment_invalid_type",
                message = "Only JPEG, PNG, WebP images and PDF documents are allowed.",
            )
        }
        if (!matchesMagicBytes(bytes, canonicalType)) {
            return ApiError(
                code = "attachment_magic_bytes_mismatch",
                message = "File content does not match its declared MIME type.",
            )
        }
        return null
    }

    fun sanitizeFileName(rawName: String?, contentType: String): String {
        val ext = extensionForContentType(contentType)
        val fallback = "receipt$ext"
        val baseOnly = rawName
            ?.substringAfterLast('/')
            ?.substringAfterLast('\\')
            ?.filterNot { it.isISOControl() || it in "\"<>|:*?" }
            ?.trim(' ', '\t', '\r', '\n', '.')
            .orEmpty()
        if (baseOnly.isEmpty()) return fallback
        return if (baseOnly.length <= 120) baseOnly else baseOnly.take(120 - ext.length).trimEnd('.', ' ') + ext
    }

    fun extensionForContentType(contentType: String): String = when (contentType.trim().lowercase(java.util.Locale.ROOT)) {
        "image/jpeg" -> ".jpg"
        "image/png" -> ".png"
        "image/webp" -> ".webp"
        "application/pdf" -> ".pdf"
        else -> ".bin"
    }

    fun inferContentTypeFromName(fileName: String?): String? {
        val lower = fileName?.trim()?.lowercase(java.util.Locale.ROOT).orEmpty()
        return when {
            lower.endsWith(".jpg") || lower.endsWith(".jpeg") -> "image/jpeg"
            lower.endsWith(".png") -> "image/png"
            lower.endsWith(".webp") -> "image/webp"
            lower.endsWith(".pdf") -> "application/pdf"
            else -> null
        }
    }

    private fun matchesMagicBytes(bytes: ByteArray, canonicalType: String): Boolean = when (canonicalType) {
        "image/png" -> startsWith(bytes, pngSig, 0)
        "image/jpeg" -> startsWith(bytes, jpegSig, 0)
        "application/pdf" -> startsWith(bytes, pdfSig, 0)
        "image/webp" -> bytes.size >= 12 && startsWith(bytes, riffSig, 0) && startsWith(bytes, webpSig, 8)
        else -> false
    }

    private fun startsWith(bytes: ByteArray, prefix: ByteArray, offset: Int): Boolean {
        if (bytes.size < offset + prefix.size) return false
        for (i in prefix.indices) {
            if (bytes[offset + i] != prefix[i]) return false
        }
        return true
    }
}

@Singleton
class ExpensesRepository @Inject constructor(
    private val apiProvider: MuhaasibApiProvider,
    @IoDispatcher private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) {
    // ─── Expenses ─────────────────────────────────────────────────────────────

    suspend fun listExpenses(
        from: String? = null,
        to: String? = null,
        category: String? = null,
        branchId: String? = null,
        page: Int = 1,
        pageSize: Int = DEFAULT_PAGE_SIZE,
        expectedGeneration: Long? = null,
    ): AppResult<ExpensePagedResultDto> = withContext(ioDispatcher) {
        safeJsonResponseCall(
            call = {
                apiProvider.expensesApi(expectedGeneration = expectedGeneration, branchId = branchId)
                    .expensesList(
                        from = from?.trim()?.takeIf { it.isNotEmpty() },
                        to = to?.trim()?.takeIf { it.isNotEmpty() },
                        category = category?.trim()?.takeIf { it.isNotEmpty() },
                        branchId = branchId?.trim()?.takeIf { it.isNotEmpty() },
                        page = page.coerceAtLeast(1),
                        pageSize = pageSize.coerceIn(1, 100),
                    )
            },
            decode = { raw -> MuhaasibJson.instance.decodeFromString(ExpensePagedResultDto.serializer(), raw) },
        )
    }

    suspend fun getMonthlyTotal(
        year: Int? = null,
        month: Int? = null,
        branchId: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<MonthlyExpenseTotalDto> = withContext(ioDispatcher) {
        safeJsonResponseCall(
            call = {
                apiProvider.expensesApi(expectedGeneration = expectedGeneration, branchId = branchId)
                    .expensesGetMonthlyTotal(
                        year = year,
                        month = month,
                        branchId = branchId?.trim()?.takeIf { it.isNotEmpty() },
                    )
            },
            decode = { raw -> MuhaasibJson.instance.decodeFromString(MonthlyExpenseTotalDto.serializer(), raw) },
        )
    }

    suspend fun createExpense(
        description: String,
        amount: BigDecimal,
        categoryName: String,
        categoryId: String?,
        expenseDate: String,
        paymentMode: String,
        paymentAccountId: String?,
        branchId: String?,
        notes: String?,
        approvalRequestId: String? = null,
        idempotencyKey: String = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
    ): AppResult<String> = withContext(ioDispatcher) {
        val result = safeJsonResponseCall(
            call = {
                apiProvider.expensesApi(expectedGeneration = expectedGeneration, branchId = branchId)
                    .expensesCreate(
                        idempotencyKey = idempotencyKey,
                        createExpenseCommand = CreateExpenseCommand(
                            description = description.trim(),
                            amount = amount,
                            category = categoryName.trim(),
                            categoryId = categoryId?.trim()?.takeIf { it.isNotEmpty() },
                            expenseDate = expenseDate.trim(),
                            branchId = branchId?.trim()?.takeIf { it.isNotEmpty() },
                            notes = notes?.trim()?.takeIf { it.isNotEmpty() },
                            paymentMode = paymentMode.trim(),
                            paymentAccountId = paymentAccountId?.trim()?.takeIf { it.isNotEmpty() },
                            approvalRequestId = approvalRequestId?.trim()?.takeIf { it.isNotEmpty() },
                        ),
                    )
            },
            decode = { raw -> MuhaasibJson.instance.decodeFromString(CreatedExpenseIdResponse.serializer(), raw) },
        )
        when (result) {
            is AppResult.Success -> {
                val createdId = result.value.id?.trim().orEmpty()
                if (createdId.isEmpty()) {
                    AppResult.Failure(
                        ApiError(
                            code = "invalid_response",
                            message = "Server did not return the created expense ID.",
                        ),
                    )
                } else {
                    AppResult.Success(createdId)
                }
            }
            is AppResult.Failure -> result
        }
    }

    // ─── Receipt Attachments ──────────────────────────────────────────────────

    suspend fun listAttachments(
        expenseId: String,
        includeRemoved: Boolean = false,
        expectedGeneration: Long? = null,
    ): AppResult<List<DocumentAttachmentDto>> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.expensesApi(expectedGeneration = expectedGeneration)
                .expensesListAttachments(id = expenseId, includeRemoved = includeRemoved)
        }
    }

    suspend fun uploadAttachment(
        expenseId: String,
        fileName: String,
        contentType: String,
        bytes: ByteArray,
        idempotencyKey: String = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
    ): AppResult<DocumentAttachmentDto> = withContext(ioDispatcher) {
        val canonicalType = contentType.trim().lowercase(java.util.Locale.ROOT)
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
            apiProvider.expensesApi(expectedGeneration = expectedGeneration)
                .expensesUploadAttachment(
                    id = expenseId,
                    idempotencyKey = idempotencyKey,
                    file = part,
                )
        }
    }

    // ─── Expense Categories ───────────────────────────────────────────────────

    suspend fun listCategories(
        includeInactive: Boolean = false,
        expectedGeneration: Long? = null,
    ): AppResult<List<ExpenseCategoryDto>> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.expenseCategoriesApi(expectedGeneration = expectedGeneration)
                .expenseCategoriesList(includeInactive = includeInactive)
        }
    }

    suspend fun createCategory(
        name: String,
        idempotencyKey: String = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
    ): AppResult<ExpenseCategoryDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.expenseCategoriesApi(expectedGeneration = expectedGeneration)
                .expenseCategoriesCreate(
                    createExpenseCategoryCommand = CreateExpenseCategoryCommand(name = name.trim()),
                    idempotencyKey = idempotencyKey,
                )
        }
    }

    suspend fun updateCategory(
        id: String,
        name: String,
        isActive: Boolean? = null,
        idempotencyKey: String = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
    ): AppResult<ExpenseCategoryDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.expenseCategoriesApi(expectedGeneration = expectedGeneration)
                .expenseCategoriesUpdate(
                    id = id,
                    updateExpenseCategoryBody = UpdateExpenseCategoryBody(name = name.trim(), isActive = isActive),
                    idempotencyKey = idempotencyKey,
                )
        }
    }

    suspend fun deactivateCategory(
        id: String,
        idempotencyKey: String = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
    ): AppResult<ExpenseCategoryDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.expenseCategoriesApi(expectedGeneration = expectedGeneration)
                .expenseCategoriesDeactivate(id = id, idempotencyKey = idempotencyKey)
        }
    }

    suspend fun activateCategory(
        id: String,
        idempotencyKey: String = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
    ): AppResult<ExpenseCategoryDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.expenseCategoriesApi(expectedGeneration = expectedGeneration)
                .expenseCategoriesActivate(id = id, idempotencyKey = idempotencyKey)
        }
    }

    // ─── Payment Accounts (CashApi) ───────────────────────────────────────────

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

    // ─── Over-Threshold Expense Approvals (ApprovalsApi) ─────────────────────

    suspend fun listExpenseApprovals(
        decision: String? = null,
        branchId: String? = null,
        page: Int = 1,
        pageSize: Int = DEFAULT_PAGE_SIZE,
        expectedGeneration: Long? = null,
    ): AppResult<PagedResultOfApprovalRequestDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.approvalsApi(expectedGeneration = expectedGeneration)
                .approvalsList(
                    decision = decision?.trim()?.takeIf { it.isNotEmpty() },
                    operationType = ApprovalOperationTypes.EXPENSE_THRESHOLD,
                    branchId = branchId?.trim()?.takeIf { it.isNotEmpty() },
                    page = page.coerceAtLeast(1),
                    pageSize = pageSize.coerceIn(1, 100),
                )
        }
    }

    suspend fun requestExpenseApproval(
        amount: BigDecimal,
        branchId: String?,
        reason: String?,
        metadata: ExpenseApprovalMetadata,
        expectedGeneration: Long? = null,
    ): AppResult<ApprovalRequestDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.approvalsApi(expectedGeneration = expectedGeneration)
                .approvalsCreate(
                    createApprovalBody = CreateApprovalBody(
                        operationType = ApprovalOperationTypes.EXPENSE_THRESHOLD,
                        entityType = "Expense",
                        branchId = branchId?.trim()?.takeIf { it.isNotEmpty() },
                        requestedValue = amount,
                        requestReason = reason?.trim()?.takeIf { it.isNotEmpty() }
                            ?: metadata.description?.trim()?.takeIf { it.isNotEmpty() }
                            ?: "Over-threshold expense",
                        metadataJson = metadata.toJson(),
                        isOffline = false,
                    ),
                )
        }
    }

    private suspend fun <T> safeJsonResponseCall(
        call: suspend () -> Response<ResponseBody>,
        decode: (String) -> T,
    ): AppResult<T> {
        return try {
            val response = call()
            if (response.isSuccessful) {
                val rawBody = response.body()?.use { it.string() }.orEmpty()
                if (rawBody.isBlank()) {
                    val rawReq = response.raw().request
                    AppResult.Failure(
                        ApiError(
                            code = "empty_response",
                            message = "Server returned an empty response.",
                            httpStatus = response.code(),
                            correlationId = response.headers()["X-Correlation-ID"],
                            traceId = response.headers()["X-Trace-ID"] ?: response.headers()["traceparent"],
                            requestMethod = rawReq.method,
                            requestPath = rawReq.url.encodedPath,
                        ),
                    )
                } else {
                    try {
                        AppResult.Success(decode(rawBody))
                    } catch (ex: Throwable) {
                        AppResult.Failure(ApiProblemParser.fromException(ex))
                    }
                }
            } else {
                val rawReq = response.raw().request
                val rawError = response.errorBody()?.use { it.string() }
                AppResult.Failure(
                    ApiProblemParser.parseHttpError(
                        statusCode = response.code(),
                        rawBody = rawError,
                        correlationIdHeader = response.headers()["X-Correlation-ID"],
                        traceIdHeader = response.headers()["X-Trace-ID"] ?: response.headers()["traceparent"],
                        requestMethod = rawReq.method,
                        requestPath = rawReq.url.encodedPath,
                    ),
                )
            }
        } catch (c: CancellationException) {
            throw c
        } catch (t: Throwable) {
            AppResult.Failure(ApiProblemParser.fromException(t))
        }
    }

    companion object {
        const val DEFAULT_PAGE_SIZE = 30
    }
}
