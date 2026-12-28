package com.muhaasib.app.data.repository

import com.muhaasib.app.api.generated.models.CompleteBusinessLedgerDto
import com.muhaasib.app.api.generated.models.CustomerOutstandingReportDto
import com.muhaasib.app.api.generated.models.DateRangeSalesReportDto
import com.muhaasib.app.api.generated.models.DayEndClosingReportDto
import com.muhaasib.app.api.generated.models.DiscountsAndReturnsReportDto
import com.muhaasib.app.api.generated.models.EmployeeAdvanceBalancesReportDto
import com.muhaasib.app.api.generated.models.MonthlySalesReportDto
import com.muhaasib.app.api.generated.models.ProfitAndLossReportDto
import com.muhaasib.app.api.generated.models.SavingsReportDto
import com.muhaasib.app.api.generated.models.StockAdjustmentsReportDto
import com.muhaasib.app.api.generated.models.SupplierOutstandingReportDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.ApiProblemParser
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.BigDecimalNumberSerializer
import com.muhaasib.app.core.network.ExportTooLargeException
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.MuhaasibJson
import com.muhaasib.app.core.network.safeApiCall
import com.muhaasib.app.core.network.safeJsonResponseCall
import com.muhaasib.app.di.IoDispatcher
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.Serializable
import okhttp3.ResponseBody
import retrofit2.Response
import java.io.ByteArrayOutputStream
import java.io.InputStream
import java.math.BigDecimal
import java.net.URLDecoder
import java.nio.charset.StandardCharsets
import java.time.Instant
import javax.inject.Inject
import javax.inject.Singleton

/**
 * Canonical classification codes aligned with `BusinessLedgerClassification` on the backend.
 */
object BusinessLedgerClassifications {
    const val SALES_REVENUE = "SALES_REVENUE"
    const val SALES_REVERSAL = "SALES_REVERSAL"
    const val CUSTOMER_PAYMENT = "CUSTOMER_PAYMENT"
    const val SAVINGS_DEPOSIT = "SAVINGS_DEPOSIT"
    const val SAVINGS_MOVEMENT = "SAVINGS_MOVEMENT"
    const val LOAN_ADVANCE = "LOAN_ADVANCE"
    const val INTERNAL_TRANSFER = "INTERNAL_TRANSFER"
    const val EXPENSE = "EXPENSE"
    const val PURCHASE = "PURCHASE"
    const val SUPPLIER_PAYMENT = "SUPPLIER_PAYMENT"
    const val SUPPLIER_RETURN = "SUPPLIER_RETURN"
    const val WORKER_CASH = "WORKER_CASH"
    const val OPENING_BALANCE = "OPENING_BALANCE"
    const val ACCOUNT_ADJUSTMENT = "ACCOUNT_ADJUSTMENT"

    val ordered: List<String> = listOf(
        SALES_REVENUE,
        SALES_REVERSAL,
        CUSTOMER_PAYMENT,
        SAVINGS_DEPOSIT,
        SAVINGS_MOVEMENT,
        LOAN_ADVANCE,
        INTERNAL_TRANSFER,
        EXPENSE,
        PURCHASE,
        SUPPLIER_PAYMENT,
        SUPPLIER_RETURN,
        WORKER_CASH,
        OPENING_BALANCE,
        ACCOUNT_ADJUSTMENT,
    )
}

/**
 * Canonical stock adjustment movement types aligned with `StockAdjustmentMovementTypes` on the backend.
 */
object StockAdjustmentMovementTypes {
    const val ADJUSTMENT = "Adjustment"
    const val STOCK_COUNT_ADJUSTMENT = "StockCountAdjustment"
    const val DAMAGED_ADJUSTMENT = "DamagedAdjustment"

    val ordered: List<String> = listOf(
        ADJUSTMENT,
        STOCK_COUNT_ADJUSTMENT,
        DAMAGED_ADJUSTMENT,
    )
}

object ReportExportFormats {
    const val CSV = "csv"
    const val XLSX = "xlsx"
    const val PDF = "pdf"

    const val MIME_CSV = "text/csv"
    const val MIME_XLSX = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
    const val MIME_PDF = "application/pdf"

    fun mimeTypeForFormat(format: String): String = when (format.trim().lowercase(java.util.Locale.ROOT)) {
        PDF -> MIME_PDF
        XLSX, "excel" -> MIME_XLSX
        else -> MIME_CSV
    }

    fun extensionForFormat(format: String): String = when (format.trim().lowercase(java.util.Locale.ROOT)) {
        PDF -> "pdf"
        XLSX, "excel" -> "xlsx"
        else -> "csv"
    }
}

/**
 * Typed local DTOs for the 3 `ReportsController` actions whose OpenAPI schema emits `ResponseBody`
 * because `[ProducesResponseType]` is omitted on the backend.
 */
@Serializable
data class DashboardLowStockItemDto(
    val productId: String = "",
    val name: String = "",
    @Serializable(with = BigDecimalNumberSerializer::class)
    val stockQty: BigDecimal = BigDecimal.ZERO,
    @Serializable(with = BigDecimalNumberSerializer::class)
    val threshold: BigDecimal = BigDecimal.ZERO,
)

@Serializable
data class DashboardTopSellingItemDto(
    val itemName: String = "",
    @Serializable(with = BigDecimalNumberSerializer::class)
    val totalQtySold: BigDecimal = BigDecimal.ZERO,
)

@Serializable
data class DashboardDailyRevenuePointDto(
    val date: String = "",
    @Serializable(with = BigDecimalNumberSerializer::class)
    val revenue: BigDecimal = BigDecimal.ZERO,
)

@Serializable
data class DashboardReportDto(
    @Serializable(with = BigDecimalNumberSerializer::class)
    val todayRevenue: BigDecimal = BigDecimal.ZERO,
    val todayInvoiceCount: Int = 0,
    @Serializable(with = BigDecimalNumberSerializer::class)
    val monthlyProfit: BigDecimal = BigDecimal.ZERO,
    val lowStockItems: List<DashboardLowStockItemDto> = emptyList(),
    val topSellingItems: List<DashboardTopSellingItemDto> = emptyList(),
    val sevenDayRevenue: List<DashboardDailyRevenuePointDto> = emptyList(),
    val pendingStockDiscrepancyCount: Int = 0,
)

@Serializable
data class DailySalesMetricsDto(
    @Serializable(with = BigDecimalNumberSerializer::class)
    val revenue: BigDecimal = BigDecimal.ZERO,
    @Serializable(with = BigDecimalNumberSerializer::class)
    val buyingCost: BigDecimal = BigDecimal.ZERO,
    @Serializable(with = BigDecimalNumberSerializer::class)
    val profit: BigDecimal = BigDecimal.ZERO,
    @Serializable(with = BigDecimalNumberSerializer::class)
    val gstCollected: BigDecimal = BigDecimal.ZERO,
    val invoiceCount: Int = 0,
    @Serializable(with = BigDecimalNumberSerializer::class)
    val itemsSold: BigDecimal = BigDecimal.ZERO,
)

@Serializable
data class DailyInventorySummaryDto(
    @Serializable(with = BigDecimalNumberSerializer::class)
    val totalStockVolume: BigDecimal = BigDecimal.ZERO,
    @Serializable(with = BigDecimalNumberSerializer::class)
    val stockWorthAtCost: BigDecimal = BigDecimal.ZERO,
    @Serializable(with = BigDecimalNumberSerializer::class)
    val retailValuation: BigDecimal = BigDecimal.ZERO,
    val lowStockCount: Int = 0,
    val outOfStockCount: Int = 0,
)

@Serializable
data class DailyPaymentBreakdownDto(
    @Serializable(with = BigDecimalNumberSerializer::class)
    val cash: BigDecimal = BigDecimal.ZERO,
    @Serializable(with = BigDecimalNumberSerializer::class)
    val upi: BigDecimal = BigDecimal.ZERO,
    @Serializable(with = BigDecimalNumberSerializer::class)
    val other: BigDecimal = BigDecimal.ZERO,
    @Serializable(with = BigDecimalNumberSerializer::class)
    val total: BigDecimal = BigDecimal.ZERO,
    @Serializable(with = BigDecimalNumberSerializer::class)
    val debitCard: BigDecimal = BigDecimal.ZERO,
    @Serializable(with = BigDecimalNumberSerializer::class)
    val creditCard: BigDecimal = BigDecimal.ZERO,
)

@Serializable
data class DailyCategorySalesDto(
    val category: String = "",
    @Serializable(with = BigDecimalNumberSerializer::class)
    val revenue: BigDecimal = BigDecimal.ZERO,
    @Serializable(with = BigDecimalNumberSerializer::class)
    val itemsSold: BigDecimal = BigDecimal.ZERO,
)

@Serializable
data class DailyItemizedSaleLineDto(
    val invoiceNumber: String = "",
    val date: String = "",
    val customerName: String = "",
    val itemName: String = "",
    @Serializable(with = BigDecimalNumberSerializer::class)
    val qty: BigDecimal = BigDecimal.ZERO,
    @Serializable(with = BigDecimalNumberSerializer::class)
    val sellingValue: BigDecimal = BigDecimal.ZERO,
    @Serializable(with = BigDecimalNumberSerializer::class)
    val costValue: BigDecimal = BigDecimal.ZERO,
    @Serializable(with = BigDecimalNumberSerializer::class)
    val gst: BigDecimal = BigDecimal.ZERO,
    val imei: String? = null,
    val paymentMode: String? = null,
)

@Serializable
data class DailyLowStockAlertDto(
    val branchId: String = "",
    val productId: String = "",
    val productVariantId: String? = null,
    val productName: String = "",
    @Serializable(with = BigDecimalNumberSerializer::class)
    val stockQty: BigDecimal = BigDecimal.ZERO,
    @Serializable(with = BigDecimalNumberSerializer::class)
    val lowStockThreshold: BigDecimal = BigDecimal.ZERO,
    val stockStatus: String = "",
)

@Serializable
data class DailyPendingStockDiscrepancyDto(
    val discrepancyId: String = "",
    val branchId: String = "",
    val saleId: String = "",
    val invoiceNumber: String = "",
    val productId: String = "",
    val productVariantId: String? = null,
    val productName: String = "",
    @Serializable(with = BigDecimalNumberSerializer::class)
    val requestedQty: BigDecimal = BigDecimal.ZERO,
    @Serializable(with = BigDecimalNumberSerializer::class)
    val availableQtyBeforeSale: BigDecimal = BigDecimal.ZERO,
    @Serializable(with = BigDecimalNumberSerializer::class)
    val shortageQty: BigDecimal = BigDecimal.ZERO,
    val isOfflineSync: Boolean = false,
)

@Serializable
data class DailySalesReportDto(
    val date: String = "",
    val sales: DailySalesMetricsDto = DailySalesMetricsDto(),
    val inventory: DailyInventorySummaryDto = DailyInventorySummaryDto(),
    val payments: DailyPaymentBreakdownDto = DailyPaymentBreakdownDto(),
    val byCategory: List<DailyCategorySalesDto> = emptyList(),
    val itemizedLog: List<DailyItemizedSaleLineDto> = emptyList(),
    @Serializable(with = BigDecimalNumberSerializer::class)
    val collectedAmount: BigDecimal = BigDecimal.ZERO,
    @Serializable(with = BigDecimalNumberSerializer::class)
    val outstandingAmount: BigDecimal = BigDecimal.ZERO,
    val lowStockAlerts: List<DailyLowStockAlertDto> = emptyList(),
    val pendingStockDiscrepancyCount: Int = 0,
    val pendingStockDiscrepancies: List<DailyPendingStockDiscrepancyDto> = emptyList(),
    @Serializable(with = BigDecimalNumberSerializer::class)
    val savingsDepositsCollected: BigDecimal = BigDecimal.ZERO,
)

@Serializable
data class BranchComparisonRowDto(
    val branchId: String = "",
    val branchName: String = "",
    @Serializable(with = BigDecimalNumberSerializer::class)
    val revenue: BigDecimal = BigDecimal.ZERO,
    val invoiceCount: Int = 0,
    @Serializable(with = BigDecimalNumberSerializer::class)
    val profit: BigDecimal = BigDecimal.ZERO,
)

@Serializable
data class BranchComparisonDto(
    val branches: List<BranchComparisonRowDto> = emptyList(),
    val consolidated: BranchComparisonRowDto = BranchComparisonRowDto(),
)

data class ExportFilePayload(
    val fileName: String,
    val mimeType: String,
    val bytes: ByteArray,
)

object ExportFileSanitizer {
    const val MAX_EXPORT_BYTES: Long = 25L * 1024L * 1024L
    private val UNSAFE_NAME_CHARS = Regex("""[^A-Za-z0-9._-]""")
    private val FILENAME_STAR_REGEX = Regex("""filename\*\s*=\s*(?:[A-Za-z0-9_-]+'[^']*')?([^;]+)""", RegexOption.IGNORE_CASE)
    private val FILENAME_REGEX = Regex("""filename\s*=\s*(?:"([^"]*)"|([^;\s]+))""", RegexOption.IGNORE_CASE)

    fun extractFileName(contentDisposition: String?, fallbackFileName: String): String {
        val raw = if (!contentDisposition.isNullOrBlank()) {
            val starMatch = FILENAME_STAR_REGEX.find(contentDisposition)?.groupValues?.getOrNull(1)
            val decodedStar = starMatch?.trim()?.trim('"')?.let { encoded ->
                runCatching { URLDecoder.decode(encoded, StandardCharsets.UTF_8.name()) }.getOrDefault(encoded)
            }
            if (!decodedStar.isNullOrBlank()) {
                decodedStar
            } else {
                val stdMatch = FILENAME_REGEX.find(contentDisposition)
                stdMatch?.groupValues?.getOrNull(1)?.takeIf { it.isNotBlank() }
                    ?: stdMatch?.groupValues?.getOrNull(2)?.takeIf { it.isNotBlank() }
            }
        } else {
            null
        }
        return sanitizeFileName(raw, fallbackFileName)
    }

    fun sanitizeFileName(rawName: String?, fallbackFileName: String): String {
        val safeFallback = cleanSingleSegment(fallbackFileName) ?: "report-export.csv"
        val candidate = rawName?.trim()?.takeIf { it.isNotEmpty() } ?: return safeFallback
        // Reject any path separators, traversal sequences, or control characters by falling back.
        if (
            candidate.contains('/') ||
            candidate.contains('\\') ||
            candidate.contains("..") ||
            candidate.any { it.code < 0x20 || it.code == 0x7F }
        ) {
            return safeFallback
        }
        val cleaned = cleanSingleSegment(candidate) ?: return safeFallback
        val expectedExt = safeFallback.substringAfterLast('.', "").lowercase(java.util.Locale.ROOT)
        if (expectedExt.isNotEmpty() && !cleaned.lowercase(java.util.Locale.ROOT).endsWith(".$expectedExt")) {
            return safeFallback
        }
        return cleaned
    }

    fun normalizeMimeType(rawContentType: String?, fallbackMimeType: String): String {
        val base = rawContentType?.substringBefore(';')?.trim()?.lowercase(java.util.Locale.ROOT).orEmpty()
        return when (base) {
            ReportExportFormats.MIME_PDF,
            ReportExportFormats.MIME_CSV,
            ReportExportFormats.MIME_XLSX,
            -> base
            else -> fallbackMimeType
        }
    }

    private fun cleanSingleSegment(value: String): String? {
        val sanitized = value
            .trim()
            .replace(UNSAFE_NAME_CHARS, "_")
            .replace(Regex("""\.{2,}"""), ".")
            .trim('.', '_', '-')
            .take(120)
        return sanitized.takeIf { it.isNotBlank() }
    }
}

/**
 * Repository wrapping all 22 generated `ReportsApi` endpoints (`api/reports`)
 * and all 9 generated `ExportsApi` endpoints (`api/exports`).
 */
@Singleton
class ReportsRepository @Inject constructor(
    private val apiProvider: MuhaasibApiProvider,
    @IoDispatcher private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) {
    private fun cleanBranchIds(branchIds: List<String>?): List<String>? =
        branchIds?.mapNotNull { it.trim().takeIf(String::isNotEmpty) }?.distinct()?.takeIf { it.isNotEmpty() }

    private fun headerBranchFor(branchIds: List<String>?): String? =
        branchIds?.singleOrNull()

    private fun headerBranchForSingle(branchId: String?): String? =
        branchId?.trim()?.takeIf(String::isNotEmpty)

    private fun reportsApi(
        expectedGeneration: Long?,
        branchId: String?,
        maxResponseBytes: Long? = null,
    ) =
        apiProvider.reportsApi(
            expectedGeneration = expectedGeneration ?: apiProvider.sessionVault.currentGeneration(),
            branchId = branchId,
            pinBranchHeader = true,
            maxResponseBytes = maxResponseBytes,
        )

    private fun exportsApi(
        expectedGeneration: Long?,
        branchId: String?,
        maxResponseBytes: Long = ExportFileSanitizer.MAX_EXPORT_BYTES,
    ) =
        apiProvider.exportsApi(
            expectedGeneration = expectedGeneration ?: apiProvider.sessionVault.currentGeneration(),
            branchId = branchId,
            pinBranchHeader = true,
            maxResponseBytes = maxResponseBytes,
        )

    // --- ReportsApi (22 endpoints) ---

    suspend fun getDashboard(
        branchIds: List<String>? = null,
        expectedGeneration: Long? = null,
    ): AppResult<DashboardReportDto> = withContext(ioDispatcher) {
        val branches = cleanBranchIds(branchIds)
        safeJsonResponseCall(
            call = { reportsApi(expectedGeneration, headerBranchFor(branches)).reportsGetDashboard(branchIds = branches) },
            decode = { MuhaasibJson.instance.decodeFromString(DashboardReportDto.serializer(), it) },
        )
    }

    suspend fun getDailySales(
        date: String? = null,
        branchIds: List<String>? = null,
        expectedGeneration: Long? = null,
    ): AppResult<DailySalesReportDto> = withContext(ioDispatcher) {
        val branches = cleanBranchIds(branchIds)
        safeJsonResponseCall(
            call = {
                reportsApi(expectedGeneration, headerBranchFor(branches)).reportsGetDailySales(
                    date = date?.trim()?.takeIf(String::isNotEmpty),
                    branchIds = branches,
                )
            },
            decode = { MuhaasibJson.instance.decodeFromString(DailySalesReportDto.serializer(), it) },
        )
    }

    suspend fun getDailySalesPdf(
        date: String? = null,
        branchIds: List<String>? = null,
        expectedGeneration: Long? = null,
    ): AppResult<ExportFilePayload> = withContext(ioDispatcher) {
        val branches = cleanBranchIds(branchIds)
        val cleanDate = date?.trim()?.takeIf(String::isNotEmpty)
        val fallback = "daily-sales-${cleanDate?.replace("-", "") ?: "today"}.pdf"
        safeExportResponseCall(fallback, ReportExportFormats.MIME_PDF) {
            reportsApi(expectedGeneration, headerBranchFor(branches), ExportFileSanitizer.MAX_EXPORT_BYTES).reportsGetDailySalesPdf(
                date = cleanDate,
                branchIds = branches,
            )
        }
    }

    suspend fun getBranchComparison(
        date: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<BranchComparisonDto> = withContext(ioDispatcher) {
        safeJsonResponseCall(
            call = {
                reportsApi(expectedGeneration, branchId = null).reportsGetBranchComparison(
                    date = date?.trim()?.takeIf(String::isNotEmpty),
                )
            },
            decode = { MuhaasibJson.instance.decodeFromString(BranchComparisonDto.serializer(), it) },
        )
    }

    suspend fun getMonthlySales(
        year: Int,
        month: Int,
        branchIds: List<String>? = null,
        expectedGeneration: Long? = null,
    ): AppResult<MonthlySalesReportDto> = withContext(ioDispatcher) {
        val branches = cleanBranchIds(branchIds)
        safeApiCall {
            reportsApi(expectedGeneration, headerBranchFor(branches)).reportsGetMonthlySales(
                year = year,
                month = month,
                branchIds = branches,
            )
        }
    }

    suspend fun getMonthlySalesPdf(
        year: Int,
        month: Int,
        branchIds: List<String>? = null,
        expectedGeneration: Long? = null,
    ): AppResult<ExportFilePayload> = withContext(ioDispatcher) {
        val branches = cleanBranchIds(branchIds)
        val fallback = "monthly-sales-${"%04d%02d".format(java.util.Locale.ROOT, year, month)}.pdf"
        safeExportResponseCall(fallback, ReportExportFormats.MIME_PDF) {
            reportsApi(expectedGeneration, headerBranchFor(branches), ExportFileSanitizer.MAX_EXPORT_BYTES).reportsGetMonthlySalesPdf(
                year = year,
                month = month,
                branchIds = branches,
            )
        }
    }

    suspend fun getBusinessLedger(
        from: String? = null,
        to: String? = null,
        branchIds: List<String>? = null,
        classifications: List<String>? = null,
        expectedGeneration: Long? = null,
    ): AppResult<CompleteBusinessLedgerDto> = withContext(ioDispatcher) {
        val branches = cleanBranchIds(branchIds)
        val classes = cleanBranchIds(classifications)
        safeApiCall {
            reportsApi(expectedGeneration, headerBranchFor(branches)).reportsGetBusinessLedger(
                from = from?.trim()?.takeIf(String::isNotEmpty),
                to = to?.trim()?.takeIf(String::isNotEmpty),
                branchIds = branches,
                classifications = classes,
            )
        }
    }

    suspend fun getBusinessLedgerPdf(
        from: String? = null,
        to: String? = null,
        branchIds: List<String>? = null,
        classifications: List<String>? = null,
        expectedGeneration: Long? = null,
    ): AppResult<ExportFilePayload> = withContext(ioDispatcher) {
        val branches = cleanBranchIds(branchIds)
        val classes = cleanBranchIds(classifications)
        val fallback = "business-ledger-${periodSlug(from, to)}.pdf"
        safeExportResponseCall(fallback, ReportExportFormats.MIME_PDF) {
            reportsApi(expectedGeneration, headerBranchFor(branches), ExportFileSanitizer.MAX_EXPORT_BYTES).reportsGetBusinessLedgerPdf(
                from = from?.trim()?.takeIf(String::isNotEmpty),
                to = to?.trim()?.takeIf(String::isNotEmpty),
                branchIds = branches,
                classifications = classes,
            )
        }
    }

    suspend fun getDayEndClosing(
        branchId: String,
        date: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<DayEndClosingReportDto> = withContext(ioDispatcher) {
        val cleanBranch = branchId.trim()
        safeApiCall {
            reportsApi(expectedGeneration, cleanBranch).reportsGetDayEndClosing(
                branchId = cleanBranch,
                date = date?.trim()?.takeIf(String::isNotEmpty),
            )
        }
    }

    suspend fun getCustomerOutstanding(
        branchId: String? = null,
        includeZeroBalance: Boolean = false,
        search: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<CustomerOutstandingReportDto> = withContext(ioDispatcher) {
        val cleanBranch = headerBranchForSingle(branchId)
        safeApiCall {
            reportsApi(expectedGeneration, cleanBranch).reportsGetCustomerOutstanding(
                branchId = cleanBranch,
                includeZeroBalance = includeZeroBalance,
                search = search?.trim()?.takeIf(String::isNotEmpty),
            )
        }
    }

    suspend fun getDateRangeSales(
        from: String? = null,
        to: String? = null,
        branchIds: List<String>? = null,
        category: String? = null,
        productId: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<DateRangeSalesReportDto> = withContext(ioDispatcher) {
        val branches = cleanBranchIds(branchIds)
        safeApiCall {
            reportsApi(expectedGeneration, headerBranchFor(branches)).reportsGetDateRangeSales(
                from = from?.trim()?.takeIf(String::isNotEmpty),
                to = to?.trim()?.takeIf(String::isNotEmpty),
                branchIds = branches,
                category = category?.trim()?.takeIf(String::isNotEmpty),
                productId = productId?.trim()?.takeIf(String::isNotEmpty),
            )
        }
    }

    suspend fun getDateRangeSalesPdf(
        from: String? = null,
        to: String? = null,
        branchIds: List<String>? = null,
        category: String? = null,
        productId: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<ExportFilePayload> = withContext(ioDispatcher) {
        val branches = cleanBranchIds(branchIds)
        val fallback = "date-range-sales-${periodSlug(from, to)}.pdf"
        safeExportResponseCall(fallback, ReportExportFormats.MIME_PDF) {
            reportsApi(expectedGeneration, headerBranchFor(branches), ExportFileSanitizer.MAX_EXPORT_BYTES).reportsGetDateRangeSalesPdf(
                from = from?.trim()?.takeIf(String::isNotEmpty),
                to = to?.trim()?.takeIf(String::isNotEmpty),
                branchIds = branches,
                category = category?.trim()?.takeIf(String::isNotEmpty),
                productId = productId?.trim()?.takeIf(String::isNotEmpty),
            )
        }
    }

    suspend fun getDiscountsAndReturns(
        from: String? = null,
        to: String? = null,
        branchIds: List<String>? = null,
        expectedGeneration: Long? = null,
    ): AppResult<DiscountsAndReturnsReportDto> = withContext(ioDispatcher) {
        val branches = cleanBranchIds(branchIds)
        safeApiCall {
            reportsApi(expectedGeneration, headerBranchFor(branches)).reportsGetDiscountsAndReturns(
                from = from?.trim()?.takeIf(String::isNotEmpty),
                to = to?.trim()?.takeIf(String::isNotEmpty),
                branchIds = branches,
            )
        }
    }

    suspend fun getDiscountsAndReturnsPdf(
        from: String? = null,
        to: String? = null,
        branchIds: List<String>? = null,
        expectedGeneration: Long? = null,
    ): AppResult<ExportFilePayload> = withContext(ioDispatcher) {
        val branches = cleanBranchIds(branchIds)
        val fallback = "discounts-returns-${periodSlug(from, to)}.pdf"
        safeExportResponseCall(fallback, ReportExportFormats.MIME_PDF) {
            reportsApi(expectedGeneration, headerBranchFor(branches), ExportFileSanitizer.MAX_EXPORT_BYTES).reportsGetDiscountsAndReturnsPdf(
                from = from?.trim()?.takeIf(String::isNotEmpty),
                to = to?.trim()?.takeIf(String::isNotEmpty),
                branchIds = branches,
            )
        }
    }

    suspend fun getSupplierOutstanding(
        branchId: String? = null,
        includeZeroBalance: Boolean = false,
        search: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<SupplierOutstandingReportDto> = withContext(ioDispatcher) {
        val cleanBranch = headerBranchForSingle(branchId)
        safeApiCall {
            reportsApi(expectedGeneration, cleanBranch).reportsGetSupplierOutstanding(
                branchId = cleanBranch,
                includeZeroBalance = includeZeroBalance,
                search = search?.trim()?.takeIf(String::isNotEmpty),
            )
        }
    }

    suspend fun getSupplierOutstandingPdf(
        branchId: String? = null,
        includeZeroBalance: Boolean = false,
        search: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<ExportFilePayload> = withContext(ioDispatcher) {
        val cleanBranch = headerBranchForSingle(branchId)
        safeExportResponseCall("supplier-outstanding.pdf", ReportExportFormats.MIME_PDF) {
            reportsApi(expectedGeneration, cleanBranch, ExportFileSanitizer.MAX_EXPORT_BYTES).reportsGetSupplierOutstandingPdf(
                branchId = cleanBranch,
                includeZeroBalance = includeZeroBalance,
                search = search?.trim()?.takeIf(String::isNotEmpty),
            )
        }
    }

    suspend fun getStockAdjustments(
        from: String? = null,
        to: String? = null,
        branchIds: List<String>? = null,
        movementTypes: List<String>? = null,
        productId: String? = null,
        userId: String? = null,
        deviceId: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<StockAdjustmentsReportDto> = withContext(ioDispatcher) {
        val branches = cleanBranchIds(branchIds)
        val types = cleanBranchIds(movementTypes)
        safeApiCall {
            reportsApi(expectedGeneration, headerBranchFor(branches)).reportsGetStockAdjustments(
                from = from?.trim()?.takeIf(String::isNotEmpty),
                to = to?.trim()?.takeIf(String::isNotEmpty),
                branchIds = branches,
                movementTypes = types,
                productId = productId?.trim()?.takeIf(String::isNotEmpty),
                userId = userId?.trim()?.takeIf(String::isNotEmpty),
                deviceId = deviceId?.trim()?.takeIf(String::isNotEmpty),
            )
        }
    }

    suspend fun getStockAdjustmentsPdf(
        from: String? = null,
        to: String? = null,
        branchIds: List<String>? = null,
        movementTypes: List<String>? = null,
        productId: String? = null,
        userId: String? = null,
        deviceId: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<ExportFilePayload> = withContext(ioDispatcher) {
        val branches = cleanBranchIds(branchIds)
        val types = cleanBranchIds(movementTypes)
        val fallback = "stock-adjustments-${periodSlug(from, to)}.pdf"
        safeExportResponseCall(fallback, ReportExportFormats.MIME_PDF) {
            reportsApi(expectedGeneration, headerBranchFor(branches), ExportFileSanitizer.MAX_EXPORT_BYTES).reportsGetStockAdjustmentsPdf(
                from = from?.trim()?.takeIf(String::isNotEmpty),
                to = to?.trim()?.takeIf(String::isNotEmpty),
                branchIds = branches,
                movementTypes = types,
                productId = productId?.trim()?.takeIf(String::isNotEmpty),
                userId = userId?.trim()?.takeIf(String::isNotEmpty),
                deviceId = deviceId?.trim()?.takeIf(String::isNotEmpty),
            )
        }
    }

    suspend fun getProfitAndLoss(
        from: String? = null,
        to: String? = null,
        branchIds: List<String>? = null,
        expectedGeneration: Long? = null,
    ): AppResult<ProfitAndLossReportDto> = withContext(ioDispatcher) {
        val branches = cleanBranchIds(branchIds)
        safeApiCall {
            reportsApi(expectedGeneration, headerBranchFor(branches)).reportsGetProfitAndLoss(
                from = from?.trim()?.takeIf(String::isNotEmpty),
                to = to?.trim()?.takeIf(String::isNotEmpty),
                branchIds = branches,
            )
        }
    }

    suspend fun getProfitAndLossPdf(
        from: String? = null,
        to: String? = null,
        branchIds: List<String>? = null,
        expectedGeneration: Long? = null,
    ): AppResult<ExportFilePayload> = withContext(ioDispatcher) {
        val branches = cleanBranchIds(branchIds)
        val fallback = "profit-and-loss-${periodSlug(from, to)}.pdf"
        safeExportResponseCall(fallback, ReportExportFormats.MIME_PDF) {
            reportsApi(expectedGeneration, headerBranchFor(branches), ExportFileSanitizer.MAX_EXPORT_BYTES).reportsGetProfitAndLossPdf(
                from = from?.trim()?.takeIf(String::isNotEmpty),
                to = to?.trim()?.takeIf(String::isNotEmpty),
                branchIds = branches,
            )
        }
    }

    suspend fun getSavingsReport(
        fromDate: String? = null,
        toDate: String? = null,
        branchId: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<SavingsReportDto> = withContext(ioDispatcher) {
        val cleanBranch = headerBranchForSingle(branchId)
        safeApiCall {
            reportsApi(expectedGeneration, cleanBranch).reportsGetSavingsReport(
                fromDate = fromDate?.trim()?.takeIf(String::isNotEmpty),
                toDate = toDate?.trim()?.takeIf(String::isNotEmpty),
                branchId = cleanBranch,
            )
        }
    }

    suspend fun getEmployeeAdvanceBalances(
        asOfDate: String? = null,
        branchId: String? = null,
        employeeUserId: String? = null,
        includeSettled: Boolean = true,
        expectedGeneration: Long? = null,
    ): AppResult<EmployeeAdvanceBalancesReportDto> = withContext(ioDispatcher) {
        val cleanBranch = headerBranchForSingle(branchId)
        safeApiCall {
            reportsApi(expectedGeneration, cleanBranch).reportsGetEmployeeAdvanceBalances(
                asOfDate = asOfDate?.trim()?.takeIf(String::isNotEmpty),
                branchId = cleanBranch,
                employeeUserId = employeeUserId?.trim()?.takeIf(String::isNotEmpty),
                includeSettled = includeSettled,
            )
        }
    }

    // --- ExportsApi (9 endpoints) ---

    suspend fun exportInventory(
        categories: List<String>? = null,
        branchIds: List<String>? = null,
        format: String = ReportExportFormats.CSV,
        expectedGeneration: Long? = null,
    ): AppResult<ExportFilePayload> = withContext(ioDispatcher) {
        val branches = cleanBranchIds(branchIds)
        val cats = cleanBranchIds(categories)
        val ext = ReportExportFormats.extensionForFormat(format)
        val mime = ReportExportFormats.mimeTypeForFormat(format)
        safeExportResponseCall("inventory.$ext", mime) {
            exportsApi(expectedGeneration, headerBranchFor(branches)).exportsExportInventory(
                categories = cats,
                branchIds = branches,
                format = format,
            )
        }
    }

    suspend fun exportGstr1(
        from: String,
        to: String,
        format: String = ReportExportFormats.CSV,
        expectedGeneration: Long? = null,
    ): AppResult<ExportFilePayload> = withContext(ioDispatcher) {
        val ext = ReportExportFormats.extensionForFormat(format)
        val mime = ReportExportFormats.mimeTypeForFormat(format)
        safeExportResponseCall("gstr1-${periodSlug(from, to)}.$ext", mime) {
            exportsApi(expectedGeneration, branchId = null).exportsExportGstr1(
                from = from.trim(),
                to = to.trim(),
                format = format,
            )
        }
    }

    suspend fun exportMonthlySales(
        year: Int,
        month: Int,
        branchIds: List<String>? = null,
        format: String = ReportExportFormats.CSV,
        expectedGeneration: Long? = null,
    ): AppResult<ExportFilePayload> = withContext(ioDispatcher) {
        val branches = cleanBranchIds(branchIds)
        val ext = ReportExportFormats.extensionForFormat(format)
        val mime = ReportExportFormats.mimeTypeForFormat(format)
        val fallback = "monthly-sales-${"%04d%02d".format(java.util.Locale.ROOT, year, month)}.$ext"
        safeExportResponseCall(fallback, mime) {
            exportsApi(expectedGeneration, headerBranchFor(branches)).exportsExportMonthlySales(
                year = year,
                month = month,
                branchIds = branches,
                format = format,
            )
        }
    }

    suspend fun exportBusinessLedger(
        from: String? = null,
        to: String? = null,
        branchIds: List<String>? = null,
        classifications: List<String>? = null,
        format: String = ReportExportFormats.CSV,
        expectedGeneration: Long? = null,
    ): AppResult<ExportFilePayload> = withContext(ioDispatcher) {
        val branches = cleanBranchIds(branchIds)
        val classes = cleanBranchIds(classifications)
        val ext = ReportExportFormats.extensionForFormat(format)
        val mime = ReportExportFormats.mimeTypeForFormat(format)
        val fallback = "business-ledger-${periodSlug(from, to)}.$ext"
        safeExportResponseCall(fallback, mime) {
            exportsApi(expectedGeneration, headerBranchFor(branches)).exportsExportBusinessLedger(
                from = from?.trim()?.takeIf(String::isNotEmpty),
                to = to?.trim()?.takeIf(String::isNotEmpty),
                branchIds = branches,
                classifications = classes,
                format = format,
            )
        }
    }

    suspend fun exportDateRangeSales(
        from: String? = null,
        to: String? = null,
        branchIds: List<String>? = null,
        category: String? = null,
        productId: String? = null,
        format: String = ReportExportFormats.CSV,
        expectedGeneration: Long? = null,
    ): AppResult<ExportFilePayload> = withContext(ioDispatcher) {
        val branches = cleanBranchIds(branchIds)
        val ext = ReportExportFormats.extensionForFormat(format)
        val mime = ReportExportFormats.mimeTypeForFormat(format)
        val fallback = "date-range-sales-${periodSlug(from, to)}.$ext"
        safeExportResponseCall(fallback, mime) {
            exportsApi(expectedGeneration, headerBranchFor(branches)).exportsExportDateRangeSales(
                from = from?.trim()?.takeIf(String::isNotEmpty),
                to = to?.trim()?.takeIf(String::isNotEmpty),
                branchIds = branches,
                category = category?.trim()?.takeIf(String::isNotEmpty),
                productId = productId?.trim()?.takeIf(String::isNotEmpty),
                format = format,
            )
        }
    }

    suspend fun exportDiscountsAndReturns(
        from: String? = null,
        to: String? = null,
        branchIds: List<String>? = null,
        format: String = ReportExportFormats.CSV,
        expectedGeneration: Long? = null,
    ): AppResult<ExportFilePayload> = withContext(ioDispatcher) {
        val branches = cleanBranchIds(branchIds)
        val ext = ReportExportFormats.extensionForFormat(format)
        val mime = ReportExportFormats.mimeTypeForFormat(format)
        val fallback = "discounts-returns-${periodSlug(from, to)}.$ext"
        safeExportResponseCall(fallback, mime) {
            exportsApi(expectedGeneration, headerBranchFor(branches)).exportsExportDiscountsAndReturns(
                from = from?.trim()?.takeIf(String::isNotEmpty),
                to = to?.trim()?.takeIf(String::isNotEmpty),
                branchIds = branches,
                format = format,
            )
        }
    }

    suspend fun exportSupplierOutstanding(
        branchId: String? = null,
        includeZeroBalance: Boolean = false,
        search: String? = null,
        format: String = ReportExportFormats.CSV,
        expectedGeneration: Long? = null,
    ): AppResult<ExportFilePayload> = withContext(ioDispatcher) {
        val cleanBranch = headerBranchForSingle(branchId)
        val ext = ReportExportFormats.extensionForFormat(format)
        val mime = ReportExportFormats.mimeTypeForFormat(format)
        safeExportResponseCall("supplier-outstanding.$ext", mime) {
            exportsApi(expectedGeneration, cleanBranch).exportsExportSupplierOutstanding(
                branchId = cleanBranch,
                includeZeroBalance = includeZeroBalance,
                search = search?.trim()?.takeIf(String::isNotEmpty),
                format = format,
            )
        }
    }

    suspend fun exportStockAdjustments(
        from: String? = null,
        to: String? = null,
        branchIds: List<String>? = null,
        movementTypes: List<String>? = null,
        productId: String? = null,
        userId: String? = null,
        deviceId: String? = null,
        format: String = ReportExportFormats.CSV,
        expectedGeneration: Long? = null,
    ): AppResult<ExportFilePayload> = withContext(ioDispatcher) {
        val branches = cleanBranchIds(branchIds)
        val types = cleanBranchIds(movementTypes)
        val ext = ReportExportFormats.extensionForFormat(format)
        val mime = ReportExportFormats.mimeTypeForFormat(format)
        val fallback = "stock-adjustments-${periodSlug(from, to)}.$ext"
        safeExportResponseCall(fallback, mime) {
            exportsApi(expectedGeneration, headerBranchFor(branches)).exportsExportStockAdjustments(
                from = from?.trim()?.takeIf(String::isNotEmpty),
                to = to?.trim()?.takeIf(String::isNotEmpty),
                branchIds = branches,
                movementTypes = types,
                productId = productId?.trim()?.takeIf(String::isNotEmpty),
                userId = userId?.trim()?.takeIf(String::isNotEmpty),
                deviceId = deviceId?.trim()?.takeIf(String::isNotEmpty),
                format = format,
            )
        }
    }

    suspend fun exportProfitAndLoss(
        from: String? = null,
        to: String? = null,
        branchIds: List<String>? = null,
        format: String = ReportExportFormats.CSV,
        expectedGeneration: Long? = null,
    ): AppResult<ExportFilePayload> = withContext(ioDispatcher) {
        val branches = cleanBranchIds(branchIds)
        val ext = ReportExportFormats.extensionForFormat(format)
        val mime = ReportExportFormats.mimeTypeForFormat(format)
        val fallback = "profit-and-loss-${periodSlug(from, to)}.$ext"
        safeExportResponseCall(fallback, mime) {
            exportsApi(expectedGeneration, headerBranchFor(branches)).exportsExportProfitAndLoss(
                from = from?.trim()?.takeIf(String::isNotEmpty),
                to = to?.trim()?.takeIf(String::isNotEmpty),
                branchIds = branches,
                format = format,
            )
        }
    }

    private fun periodSlug(from: String?, to: String?): String {
        val f = from?.trim()?.replace("-", "")?.takeIf { it.isNotEmpty() }
        val t = to?.trim()?.replace("-", "")?.takeIf { it.isNotEmpty() }
        return when {
            f != null && t != null -> "$f-$t"
            f != null -> f
            t != null -> t
            else -> "period"
        }
    }

    private suspend fun safeExportResponseCall(
        fallbackFileName: String,
        fallbackMimeType: String,
        maxBytes: Long = ExportFileSanitizer.MAX_EXPORT_BYTES,
        call: suspend () -> Response<ResponseBody>,
    ): AppResult<ExportFilePayload> = safeCappedDownloadCall(
        fallbackFileName = fallbackFileName,
        fallbackMimeType = fallbackMimeType,
        maxBytes = maxBytes,
        oversizedCode = "export_too_large",
        oversizedMessage = "Export file exceeds the 25 MB mobile download limit.",
        emptyMessage = "Server returned an empty export file.",
        call = call,
    )
}

/**
 * Shared capped binary download helper used by exports and opening-balance templates.
 */
internal suspend fun safeCappedDownloadCall(
    fallbackFileName: String,
    fallbackMimeType: String,
    maxBytes: Long,
    oversizedCode: String,
    oversizedMessage: String,
    emptyMessage: String,
    call: suspend () -> Response<ResponseBody>,
): AppResult<ExportFilePayload> = try {
    val response = call()
    if (response.isSuccessful) {
        val rawReq = response.raw().request
        val body = response.body()
        val readOutcome = body?.use { it.byteStream().readCappedBytes(maxBytes) }
        when (readOutcome) {
            null -> AppResult.Failure(
                ApiError(
                    code = "empty_response",
                    message = emptyMessage,
                    httpStatus = response.code(),
                    correlationId = response.headers()["X-Correlation-ID"],
                    traceId = response.headers()["X-Trace-ID"] ?: response.headers()["traceparent"],
                    requestMethod = rawReq.method,
                    requestPath = rawReq.url.encodedPath,
                    occurredAtUtc = Instant.now().toString(),
                ),
            )
            is CappedReadResult.Oversized -> AppResult.Failure(
                ApiError(
                    code = oversizedCode,
                    message = oversizedMessage,
                    httpStatus = response.code(),
                    correlationId = response.headers()["X-Correlation-ID"],
                    traceId = response.headers()["X-Trace-ID"] ?: response.headers()["traceparent"],
                    requestMethod = rawReq.method,
                    requestPath = rawReq.url.encodedPath,
                    occurredAtUtc = Instant.now().toString(),
                ),
            )
            is CappedReadResult.Success -> if (readOutcome.bytes.isEmpty()) {
                AppResult.Failure(
                    ApiError(
                        code = "empty_response",
                        message = emptyMessage,
                        httpStatus = response.code(),
                        correlationId = response.headers()["X-Correlation-ID"],
                        traceId = response.headers()["X-Trace-ID"] ?: response.headers()["traceparent"],
                        requestMethod = rawReq.method,
                        requestPath = rawReq.url.encodedPath,
                        occurredAtUtc = Instant.now().toString(),
                    ),
                )
            } else {
                val fileName = ExportFileSanitizer.extractFileName(
                    contentDisposition = response.headers()["Content-Disposition"],
                    fallbackFileName = fallbackFileName,
                )
                val mimeType = ExportFileSanitizer.normalizeMimeType(
                    rawContentType = response.headers()["Content-Type"],
                    fallbackMimeType = fallbackMimeType,
                )
                AppResult.Success(ExportFilePayload(fileName = fileName, mimeType = mimeType, bytes = readOutcome.bytes))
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
} catch (_: ExportTooLargeException) {
    AppResult.Failure(
        ApiError(
            code = oversizedCode,
            message = oversizedMessage,
        ),
    )
} catch (t: Throwable) {
    AppResult.Failure(ApiProblemParser.fromException(t))
}

private sealed interface CappedReadResult {
    data class Success(val bytes: ByteArray) : CappedReadResult
    data object Oversized : CappedReadResult
}

private fun InputStream.readCappedBytes(maxBytes: Long): CappedReadResult {
    val out = ByteArrayOutputStream()
    val buffer = ByteArray(16 * 1024)
    var total = 0L
    while (true) {
        val read = read(buffer)
        if (read <= 0) break
        total += read
        if (total > maxBytes) {
            return CappedReadResult.Oversized
        }
        out.write(buffer, 0, read)
    }
    return CappedReadResult.Success(out.toByteArray())
}
