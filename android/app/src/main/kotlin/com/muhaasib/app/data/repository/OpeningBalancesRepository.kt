package com.muhaasib.app.data.repository

import com.muhaasib.app.api.generated.models.ConfigureOpeningBalanceSessionRequest
import com.muhaasib.app.api.generated.models.ImportResult
import com.muhaasib.app.api.generated.models.ImportSupplierInvoiceCommand
import com.muhaasib.app.api.generated.models.OpeningBalanceBatchDetailDto
import com.muhaasib.app.api.generated.models.OpeningBalanceBatchSummaryDto
import com.muhaasib.app.api.generated.models.OpeningBalanceCategoryControlTotalInput
import com.muhaasib.app.api.generated.models.OpeningBalanceJournalEntryDto
import com.muhaasib.app.api.generated.models.OpeningBalanceReconciliationReportDto
import com.muhaasib.app.api.generated.models.OpeningBalanceSessionDto
import com.muhaasib.app.api.generated.models.OpeningBalanceStatusDto
import com.muhaasib.app.api.generated.models.OpeningBalanceStatusDtoSession
import com.muhaasib.app.api.generated.models.SignOffOpeningBalanceRequest
import com.muhaasib.app.api.generated.models.StageManualOpeningBalanceRequest
import com.muhaasib.app.api.generated.models.SupplierInvoiceImportLine
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.safeApiCall
import com.muhaasib.app.di.IoDispatcher
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.MultipartBody
import okhttp3.RequestBody.Companion.toRequestBody
import java.math.BigDecimal
import java.math.RoundingMode
import java.util.UUID
import javax.inject.Inject
import javax.inject.Singleton

/**
 * Limits aligned with `Muhaasib.Domain.OpeningBalances.OpeningBalanceLimits`.
 */
object OpeningBalanceLimits {
    const val MAX_ROWS_PER_BATCH: Int = 5_000
    const val MAX_FILE_SIZE_BYTES: Int = 5 * 1024 * 1024
    const val MAX_NOTES_LENGTH: Int = 500
    const val MAX_TEMPLATE_DOWNLOAD_BYTES: Long = 10L * 1024L * 1024L
    val MAX_AMOUNT: BigDecimal = BigDecimal("9999999999999999.99")
}

object OpeningBalanceAccountSides {
    const val ASSET = "Asset"
    const val LIABILITY = "Liability"
    const val EQUITY = "Equity"
}

object OpeningBalanceSessionStatuses {
    const val DRAFT = "Draft"
    const val COMPLETED = "Completed"
}

object OpeningBalanceBatchStatuses {
    const val STAGED = "Staged"
    const val POSTED = "Posted"
    const val DISCARDED = "Discarded"

    val ordered: List<String> = listOf(STAGED, POSTED, DISCARDED)
}

object OpeningBalanceSourceFormats {
    const val MANUAL = "Manual"
    const val CSV = "Csv"
    const val XLSX = "Xlsx"
}

data class OpeningBalanceCategoryMeta(
    val code: String,
    val accountCode: String,
    val accountSide: String,
    val headers: List<String>,
)

/**
 * Canonical 10 opening-balance categories and template column headers aligned with
 * `OpeningBalanceCategory` and `OpeningBalanceTemplates` on the backend.
 */
object OpeningBalanceCategories {
    const val CUSTOMERS = "Customers"
    const val SUPPLIERS = "Suppliers"
    const val SAVINGS = "Savings"
    const val INVENTORY = "Inventory"
    const val SHOP_CASH = "ShopCash"
    const val WORKER_CASH = "WorkerCash"
    const val BANK = "Bank"
    const val UPI = "Upi"
    const val CARD_CLEARING = "CardClearing"
    const val PENDING_VERIFICATION_CLEARING = "PendingVerificationClearing"

    val ordered: List<OpeningBalanceCategoryMeta> = listOf(
        OpeningBalanceCategoryMeta(
            code = CUSTOMERS,
            accountCode = "OB-AR-CUST",
            accountSide = OpeningBalanceAccountSides.ASSET,
            headers = listOf("external_ref", "name", "phone", "gstin", "address", "labels", "credit_limit", "opening_balance", "notes"),
        ),
        OpeningBalanceCategoryMeta(
            code = SUPPLIERS,
            accountCode = "OB-AP-SUPP",
            accountSide = OpeningBalanceAccountSides.LIABILITY,
            headers = listOf("external_ref", "name", "phone", "address", "brand_or_category", "opening_balance", "notes"),
        ),
        OpeningBalanceCategoryMeta(
            code = SAVINGS,
            accountCode = "OB-LIAB-SAV",
            accountSide = OpeningBalanceAccountSides.LIABILITY,
            headers = listOf("external_ref", "customer_phone", "customer_name", "opening_balance", "notes"),
        ),
        OpeningBalanceCategoryMeta(
            code = INVENTORY,
            accountCode = "OB-ASSET-INV",
            accountSide = OpeningBalanceAccountSides.ASSET,
            headers = listOf("external_ref", "branch_code", "sku", "product_name", "category", "sell_price", "gst_rate", "qty", "unit_cost", "notes"),
        ),
        OpeningBalanceCategoryMeta(
            code = SHOP_CASH,
            accountCode = "OB-CASH-SHOP",
            accountSide = OpeningBalanceAccountSides.ASSET,
            headers = listOf("external_ref", "branch_code", "account_code", "account_name", "opening_balance", "notes"),
        ),
        OpeningBalanceCategoryMeta(
            code = WORKER_CASH,
            accountCode = "OB-CASH-WORKER",
            accountSide = OpeningBalanceAccountSides.ASSET,
            headers = listOf("external_ref", "worker_email", "branch_code", "opening_balance", "notes"),
        ),
        OpeningBalanceCategoryMeta(
            code = BANK,
            accountCode = "OB-BANK",
            accountSide = OpeningBalanceAccountSides.ASSET,
            headers = listOf("external_ref", "account_code", "account_name", "bank_name", "account_last4", "opening_balance", "notes"),
        ),
        OpeningBalanceCategoryMeta(
            code = UPI,
            accountCode = "OB-UPI",
            accountSide = OpeningBalanceAccountSides.ASSET,
            headers = listOf("external_ref", "account_code", "account_name", "upi_vpa", "opening_balance", "notes"),
        ),
        OpeningBalanceCategoryMeta(
            code = CARD_CLEARING,
            accountCode = "OB-CARD-CLR",
            accountSide = OpeningBalanceAccountSides.ASSET,
            headers = listOf("external_ref", "account_code", "account_name", "opening_balance", "notes"),
        ),
        OpeningBalanceCategoryMeta(
            code = PENDING_VERIFICATION_CLEARING,
            accountCode = "OB-PEND-CLR",
            accountSide = OpeningBalanceAccountSides.ASSET,
            headers = listOf("external_ref", "account_code", "account_name", "opening_balance", "notes"),
        ),
    )

    val codes: List<String> = ordered.map { it.code }

    fun metaFor(code: String): OpeningBalanceCategoryMeta? =
        ordered.firstOrNull { it.code.equals(code.trim(), ignoreCase = true) }
}

/**
 * Maps the `allOf` wrapper emitted by OpenAPI Generator on `OpeningBalanceStatusDto.session`
 * into the canonical [OpeningBalanceSessionDto].
 */
fun OpeningBalanceStatusDtoSession.toSessionDto(): OpeningBalanceSessionDto =
    OpeningBalanceSessionDto(
        id = id,
        asOfDate = asOfDate,
        status = status,
        enteredControlTotals = enteredControlTotals,
        signedOffByUserId = signedOffByUserId,
        signedOffByDeviceId = signedOffByDeviceId,
        signedOffAt = signedOffAt,
        signOffNotes = signOffNotes,
        createdAt = createdAt,
        updatedAt = updatedAt,
        rowVersion = rowVersion,
    )

object OpeningBalanceFileValidator {
    private val allowedExtensions = setOf("csv", "xlsx")
    private val unsafeChars = Regex("""[^A-Za-z0-9._-]""")

    fun extensionOf(fileName: String): String {
        val cleaned = fileName.substringAfterLast('/').substringAfterLast('\\').trim()
        val dot = cleaned.lastIndexOf('.')
        return if (dot >= 0 && dot < cleaned.lastIndex) cleaned.substring(dot + 1).lowercase(java.util.Locale.ROOT) else ""
    }

    fun validate(fileName: String, bytes: ByteArray): ApiError? {
        if (bytes.isEmpty()) {
            return ApiError(
                code = "opening_balance_file_empty",
                message = "The selected file is empty.",
            )
        }
        if (bytes.size > OpeningBalanceLimits.MAX_FILE_SIZE_BYTES) {
            return ApiError(
                code = "opening_balance_file_too_large",
                message = "File exceeds the 5 MB upload limit.",
            )
        }
        val ext = extensionOf(fileName)
        if (ext !in allowedExtensions) {
            return ApiError(
                code = "invalid_opening_balance_format",
                message = "Only .csv and .xlsx files are supported.",
            )
        }
        return null
    }

    fun contentTypeFor(fileName: String): String =
        if (extensionOf(fileName) == "xlsx") ReportExportFormats.MIME_XLSX else ReportExportFormats.MIME_CSV

    fun sanitizeFileName(rawName: String): String {
        val ext = extensionOf(rawName).takeIf { it in allowedExtensions } ?: "csv"
        val baseSegment = rawName
            .substringAfterLast('/')
            .substringAfterLast('\\')
            .substringBeforeLast('.', rawName)
            .replace(unsafeChars, "_")
            .trim('.', '_', '-')
            .take(100)
            .ifBlank { "opening-balance-import" }
        return "$baseSegment.$ext"
    }
}

data class ParsedSupplierInvoiceCsv(
    val lines: List<SupplierInvoiceImportLine>,
    val errors: List<String>,
)

/**
 * RFC-4180 CSV parser for `ImportsController.ImportSupplierInvoice` lines.
 * Accepts UTF-8 BOM, CRLF/LF/CR, quoted fields, and escaped quotes (`""`).
 */
object SupplierInvoiceCsvParser {
    private val plainDecimalRegex = Regex("""^\d{1,14}(?:\.\d{1,2})?$""")

    fun parse(rawText: String): ParsedSupplierInvoiceCsv {
        val withoutBom = rawText.removePrefix("\uFEFF")
        val recordsResult = parseRecords(withoutBom)
        if (recordsResult.error != null) {
            return ParsedSupplierInvoiceCsv(emptyList(), listOf(recordsResult.error))
        }
        val nonEmpty = recordsResult.records.filter { row -> row.any { it.isNotBlank() } }
        if (nonEmpty.isEmpty()) {
            return ParsedSupplierInvoiceCsv(emptyList(), listOf("CSV file is empty."))
        }
        val headers = nonEmpty.first().map { normalizeHeader(it) }
        val nameIdx = headers.indexOfFirst { it in setOf("product_name_raw", "product_name", "product", "name") }
        val hsnIdx = headers.indexOfFirst { it in setOf("hsn_code", "hsn") }
        val qtyIdx = headers.indexOfFirst { it in setOf("qty", "quantity") }
        val rateIdx = headers.indexOfFirst { it in setOf("rate", "unit_cost", "cost", "price") }
        val imeiIdx = headers.indexOfFirst { it in setOf("imei", "serial", "serial_no") }

        val errors = mutableListOf<String>()
        if (nameIdx < 0) errors.add("Missing required column: product_name (or product_name_raw).")
        if (qtyIdx < 0) errors.add("Missing required column: qty (or quantity).")
        if (rateIdx < 0) errors.add("Missing required column: rate (or unit_cost).")
        if (errors.isNotEmpty()) {
            return ParsedSupplierInvoiceCsv(emptyList(), errors)
        }

        val dataRows = nonEmpty.drop(1)
        if (dataRows.isEmpty()) {
            return ParsedSupplierInvoiceCsv(emptyList(), listOf("CSV contains headers but no invoice lines."))
        }
        if (dataRows.size > OpeningBalanceLimits.MAX_ROWS_PER_BATCH) {
            return ParsedSupplierInvoiceCsv(
                emptyList(),
                listOf("CSV exceeds maximum of ${OpeningBalanceLimits.MAX_ROWS_PER_BATCH} rows."),
            )
        }

        val lines = mutableListOf<SupplierInvoiceImportLine>()
        dataRows.forEachIndexed { idx, row ->
            val lineNo = idx + 2 // 1-indexed including header
            if (row.size != headers.size) {
                errors.add("Row $lineNo: expected ${headers.size} column(s) but found ${row.size}. Check commas and quoting.")
                return@forEachIndexed
            }
            val productName = row.getOrNull(nameIdx)?.trim().orEmpty()
            val hsn = if (hsnIdx >= 0) row.getOrNull(hsnIdx)?.trim()?.takeIf { it.isNotEmpty() } else null
            val qtyRaw = row.getOrNull(qtyIdx)?.replace(",", "")?.trim().orEmpty()
            val rateRaw = row.getOrNull(rateIdx)?.replace(",", "")?.trim().orEmpty()
            val imei = if (imeiIdx >= 0) row.getOrNull(imeiIdx)?.trim()?.takeIf { it.isNotEmpty() } else null

            var rowValid = true
            if (productName.isEmpty()) {
                errors.add("Row $lineNo: product_name is required.")
                rowValid = false
            }
            val qty = com.muhaasib.app.core.uom.QuantityUtils.parseDecimal(qtyRaw)
            if (qty == null) {
                errors.add("Row $lineNo: qty '$qtyRaw' must be a positive number with up to 3 decimal places.")
                rowValid = false
            }
            val rate = parseNonNegativeRate(rateRaw)
            if (rate == null) {
                errors.add("Row $lineNo: rate '$rateRaw' must be a non-negative amount with up to 2 decimal places.")
                rowValid = false
            }
            if (rowValid && qty != null && rate != null) {
                lines.add(
                    SupplierInvoiceImportLine(
                        productNameRaw = productName,
                        hsnCode = hsn,
                        qty = qty,
                        rate = rate,
                        imei = imei,
                    ),
                )
            }
        }
        return if (errors.isNotEmpty()) {
            ParsedSupplierInvoiceCsv(emptyList(), errors)
        } else {
            ParsedSupplierInvoiceCsv(lines, emptyList())
        }
    }

    internal fun parseNonNegativeRate(raw: String): BigDecimal? {
        val cleaned = raw.replace(",", "").trim()
        if (cleaned.isEmpty() || !plainDecimalRegex.matches(cleaned)) return null
        val parsed = cleaned.toBigDecimalOrNull() ?: return null
        if (parsed < BigDecimal.ZERO) return null
        val scaled = parsed.setScale(2, RoundingMode.UNNECESSARY)
        return scaled.takeIf { it <= OpeningBalanceLimits.MAX_AMOUNT }
    }

    private fun normalizeHeader(raw: String): String =
        raw.trim().lowercase(java.util.Locale.ROOT).replace(Regex("""[\s-]+"""), "_")

    private data class CsvRecordsResult(
        val records: List<List<String>>,
        val error: String? = null,
    )

    private fun parseRecords(text: String): CsvRecordsResult {
        val records = mutableListOf<List<String>>()
        val currentRow = mutableListOf<String>()
        val field = StringBuilder()
        var inQuotes = false
        var i = 0
        while (i < text.length) {
            val ch = text[i]
            if (inQuotes) {
                if (ch == '"') {
                    if (i + 1 < text.length && text[i + 1] == '"') {
                        field.append('"')
                        i += 1
                    } else {
                        inQuotes = false
                    }
                } else {
                    field.append(ch)
                }
            } else {
                when (ch) {
                    '"' -> if (field.isEmpty()) inQuotes = true else field.append(ch)
                    ',' -> {
                        currentRow.add(field.toString())
                        field.clear()
                    }
                    '\r' -> {
                        currentRow.add(field.toString())
                        field.clear()
                        records.add(currentRow.toList())
                        currentRow.clear()
                        if (i + 1 < text.length && text[i + 1] == '\n') {
                            i += 1
                        }
                    }
                    '\n' -> {
                        currentRow.add(field.toString())
                        field.clear()
                        records.add(currentRow.toList())
                        currentRow.clear()
                    }
                    else -> field.append(ch)
                }
            }
            i += 1
        }
        if (inQuotes) {
            return CsvRecordsResult(emptyList(), "CSV contains an unterminated quoted field.")
        }
        if (field.isNotEmpty() || currentRow.isNotEmpty()) {
            currentRow.add(field.toString())
            records.add(currentRow.toList())
        }
        return CsvRecordsResult(records)
    }
}

/**
 * Parses a plain non-negative monetary amount up to 2 decimal places without `Double`/`Float`,
 * aligning with `OpeningBalanceHelper.TryParseNonNegativeMoney` on the backend.
 */
object OpeningBalanceMoneyParser {
    private val exactTwoDecimalRegex = Regex("""^\d{1,16}(?:\.\d{1,2})?$""")

    fun parseNonNegative(raw: String): BigDecimal? {
        val cleaned = raw.replace(",", "").trim()
        if (cleaned.isEmpty()) return BigDecimal.ZERO.setScale(2, RoundingMode.HALF_UP)
        if (!exactTwoDecimalRegex.matches(cleaned)) return null
        val parsed = cleaned.toBigDecimalOrNull() ?: return null
        if (parsed < BigDecimal.ZERO || parsed > OpeningBalanceLimits.MAX_AMOUNT) return null
        return parsed.setScale(2, RoundingMode.UNNECESSARY)
    }
}

/**
 * Repository wrapping all 13 generated `OpeningBalancesApi` endpoints (`api/opening-balances`)
 * and the 1 generated `ImportsApi` endpoint (`api/imports/supplier-invoice`).
 */
@Singleton
class OpeningBalancesRepository @Inject constructor(
    private val apiProvider: MuhaasibApiProvider,
    @IoDispatcher private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) {
    private fun openingBalancesApi(
        expectedGeneration: Long?,
        maxResponseBytes: Long? = null,
    ) = apiProvider.openingBalancesApi(
        expectedGeneration = expectedGeneration ?: apiProvider.sessionVault.currentGeneration(),
        maxResponseBytes = maxResponseBytes,
    )

    private fun importsApi(
        expectedGeneration: Long?,
        branchId: String?,
    ) = apiProvider.importsApi(
        expectedGeneration = expectedGeneration ?: apiProvider.sessionVault.currentGeneration(),
        branchId = branchId?.trim()?.takeIf { it.isNotEmpty() },
        pinBranchHeader = true,
    )

    // ─── OpeningBalancesApi (13 endpoints) ────────────────────────────────────

    suspend fun getStatus(
        expectedGeneration: Long? = null,
    ): AppResult<OpeningBalanceStatusDto> = withContext(ioDispatcher) {
        safeApiCall { openingBalancesApi(expectedGeneration).openingBalancesGetStatus() }
    }

    suspend fun configureSession(
        asOfDate: String,
        controlTotals: List<OpeningBalanceCategoryControlTotalInput>,
        idempotencyKey: UUID,
        expectedGeneration: Long? = null,
    ): AppResult<OpeningBalanceSessionDto> = withContext(ioDispatcher) {
        safeApiCall {
            openingBalancesApi(expectedGeneration).openingBalancesConfigureSession(
                idempotencyKey = idempotencyKey,
                configureOpeningBalanceSessionRequest = ConfigureOpeningBalanceSessionRequest(
                    asOfDate = asOfDate.trim(),
                    controlTotals = controlTotals,
                ),
            )
        }
    }

    suspend fun downloadCombinedWorkbookTemplate(
        expectedGeneration: Long? = null,
    ): AppResult<ExportFilePayload> = withContext(ioDispatcher) {
        safeCappedDownloadCall(
            fallbackFileName = "muhaasib-opening-balances-template.xlsx",
            fallbackMimeType = ReportExportFormats.MIME_XLSX,
            maxBytes = OpeningBalanceLimits.MAX_TEMPLATE_DOWNLOAD_BYTES,
            oversizedCode = "template_too_large",
            oversizedMessage = "Template file exceeds the 10 MB mobile download limit.",
            emptyMessage = "Server returned an empty template file.",
            call = {
                openingBalancesApi(
                    expectedGeneration = expectedGeneration,
                    maxResponseBytes = OpeningBalanceLimits.MAX_TEMPLATE_DOWNLOAD_BYTES,
                ).openingBalancesDownloadCombinedWorkbookTemplate()
            },
        )
    }

    suspend fun downloadCategoryTemplate(
        category: String,
        format: String = "csv",
        expectedGeneration: Long? = null,
    ): AppResult<ExportFilePayload> = withContext(ioDispatcher) {
        val cleanFormat = if (format.trim().equals("xlsx", ignoreCase = true)) "xlsx" else "csv"
        val cleanCategory = category.trim()
        val mime = if (cleanFormat == "xlsx") ReportExportFormats.MIME_XLSX else ReportExportFormats.MIME_CSV
        safeCappedDownloadCall(
            fallbackFileName = "opening-balance-${cleanCategory.lowercase(java.util.Locale.ROOT)}.$cleanFormat",
            fallbackMimeType = mime,
            maxBytes = OpeningBalanceLimits.MAX_TEMPLATE_DOWNLOAD_BYTES,
            oversizedCode = "template_too_large",
            oversizedMessage = "Template file exceeds the 10 MB mobile download limit.",
            emptyMessage = "Server returned an empty template file.",
            call = {
                openingBalancesApi(
                    expectedGeneration = expectedGeneration,
                    maxResponseBytes = OpeningBalanceLimits.MAX_TEMPLATE_DOWNLOAD_BYTES,
                ).openingBalancesDownloadCategoryTemplate(
                    category = cleanCategory,
                    format = cleanFormat,
                )
            },
        )
    }

    suspend fun stageManualBatch(
        category: String,
        asOfDate: String?,
        rows: List<Map<String, String>>,
        idempotencyKey: UUID,
        expectedGeneration: Long? = null,
    ): AppResult<OpeningBalanceBatchDetailDto> = withContext(ioDispatcher) {
        safeApiCall {
            openingBalancesApi(expectedGeneration).openingBalancesStageManualBatch(
                idempotencyKey = idempotencyKey,
                stageManualOpeningBalanceRequest = StageManualOpeningBalanceRequest(
                    category = category.trim(),
                    asOfDate = asOfDate?.trim()?.takeIf { it.isNotEmpty() },
                    rows = rows,
                ),
            )
        }
    }

    suspend fun stageFileImport(
        category: String,
        fileName: String,
        bytes: ByteArray,
        asOfDate: String?,
        idempotencyKey: UUID,
        expectedGeneration: Long? = null,
    ): AppResult<OpeningBalanceBatchDetailDto> = withContext(ioDispatcher) {
        val validationError = OpeningBalanceFileValidator.validate(fileName, bytes)
        if (validationError != null) {
            return@withContext AppResult.Failure(validationError)
        }
        val safeName = OpeningBalanceFileValidator.sanitizeFileName(fileName)
        val mime = OpeningBalanceFileValidator.contentTypeFor(safeName)
        val filePart = MultipartBody.Part.createFormData(
            name = "file",
            filename = safeName,
            body = bytes.toRequestBody(mime.toMediaType()),
        )
        safeApiCall {
            openingBalancesApi(expectedGeneration).openingBalancesStageFileImport(
                idempotencyKey = idempotencyKey,
                category = category.trim(),
                file = filePart,
                asOfDate = asOfDate?.trim()?.takeIf { it.isNotEmpty() },
            )
        }
    }

    suspend fun getBatches(
        category: String? = null,
        status: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<List<OpeningBalanceBatchSummaryDto>> = withContext(ioDispatcher) {
        safeApiCall {
            openingBalancesApi(expectedGeneration).openingBalancesGetBatches(
                category = category?.trim()?.takeIf { it.isNotEmpty() },
                status = status?.trim()?.takeIf { it.isNotEmpty() },
            )
        }
    }

    suspend fun getBatchById(
        batchId: String,
        expectedGeneration: Long? = null,
    ): AppResult<OpeningBalanceBatchDetailDto> = withContext(ioDispatcher) {
        safeApiCall {
            openingBalancesApi(expectedGeneration).openingBalancesGetBatchById(batchId = batchId.trim())
        }
    }

    suspend fun commitBatch(
        batchId: String,
        idempotencyKey: UUID,
        expectedGeneration: Long? = null,
    ): AppResult<OpeningBalanceBatchDetailDto> = withContext(ioDispatcher) {
        safeApiCall {
            openingBalancesApi(expectedGeneration).openingBalancesCommitBatch(
                batchId = batchId.trim(),
                idempotencyKey = idempotencyKey,
            )
        }
    }

    suspend fun discardBatch(
        batchId: String,
        expectedGeneration: Long? = null,
    ): AppResult<OpeningBalanceBatchSummaryDto> = withContext(ioDispatcher) {
        safeApiCall {
            openingBalancesApi(expectedGeneration).openingBalancesDiscardBatch(batchId = batchId.trim())
        }
    }

    suspend fun getReconciliation(
        expectedGeneration: Long? = null,
    ): AppResult<OpeningBalanceReconciliationReportDto> = withContext(ioDispatcher) {
        safeApiCall { openingBalancesApi(expectedGeneration).openingBalancesGetReconciliation() }
    }

    suspend fun getJournal(
        category: String? = null,
        batchId: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<List<OpeningBalanceJournalEntryDto>> = withContext(ioDispatcher) {
        safeApiCall {
            openingBalancesApi(expectedGeneration).openingBalancesGetJournal(
                category = category?.trim()?.takeIf { it.isNotEmpty() },
                batchId = batchId?.trim()?.takeIf { it.isNotEmpty() },
            )
        }
    }

    suspend fun signOff(
        notes: String?,
        idempotencyKey: UUID,
        expectedGeneration: Long? = null,
    ): AppResult<OpeningBalanceReconciliationReportDto> = withContext(ioDispatcher) {
        val cleanNotes = notes?.trim()?.takeIf { it.isNotEmpty() }
        if (cleanNotes != null && cleanNotes.length > OpeningBalanceLimits.MAX_NOTES_LENGTH) {
            return@withContext AppResult.Failure(
                ApiError(
                    code = "notes_too_long",
                    message = "Notes cannot exceed ${OpeningBalanceLimits.MAX_NOTES_LENGTH} characters.",
                ),
            )
        }
        safeApiCall {
            openingBalancesApi(expectedGeneration).openingBalancesSignOff(
                idempotencyKey = idempotencyKey,
                signOffOpeningBalanceRequest = SignOffOpeningBalanceRequest(notes = cleanNotes),
            )
        }
    }

    // ─── ImportsApi (1 endpoint) ──────────────────────────────────────────────

    suspend fun importSupplierInvoice(
        branchId: String,
        supplierId: String,
        supplierInvoiceNo: String,
        invoiceDate: String,
        sourceRef: String,
        lines: List<SupplierInvoiceImportLine>,
        idempotencyKey: String,
        expectedGeneration: Long? = null,
    ): AppResult<ImportResult> = withContext(ioDispatcher) {
        val cleanBranch = branchId.trim()
        if (cleanBranch.isEmpty()) {
            return@withContext AppResult.Failure(
                ApiError(
                    code = "branch_required",
                    message = "Select an active shop before importing a supplier invoice.",
                ),
            )
        }
        safeApiCall {
            importsApi(expectedGeneration, cleanBranch).importsImportSupplierInvoice(
                importSupplierInvoiceCommand = ImportSupplierInvoiceCommand(
                    supplierId = supplierId.trim(),
                    supplierInvoiceNo = supplierInvoiceNo.trim(),
                    invoiceDate = invoiceDate.trim(),
                    sourceRef = sourceRef.trim(),
                    lines = lines,
                ),
                idempotencyKey = idempotencyKey,
            )
        }
    }
}
