package com.muhaasib.app.data.repository

import com.muhaasib.app.BuildConfig
import com.muhaasib.app.api.generated.models.ClientDiagnosticReportItem
import com.muhaasib.app.api.generated.models.DiagnosticLogsPageDto
import com.muhaasib.app.api.generated.models.UploadClientDiagnosticsCommand
import com.muhaasib.app.api.generated.models.UploadClientDiagnosticsResult
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.ApiProblemParser
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.ClockProvider
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.safeApiCall
import com.muhaasib.app.core.security.LogSanitizer
import com.muhaasib.app.di.IoDispatcher
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.time.Instant
import java.time.LocalDate
import java.time.OffsetDateTime
import java.time.ZoneOffset
import java.util.UUID
import javax.inject.Inject
import javax.inject.Singleton

object DiagnosticFiltersConfig {
    const val MAX_PAGE_SIZE = 200
    const val DEFAULT_PAGE_SIZE = 50
    const val MAX_WINDOW_ENTRIES = 5_000
    const val MAX_EXPORT_LIMIT = 5_000
    const val DEFAULT_EXPORT_LIMIT = 1_000

    val sources: List<String> = listOf("all", "server", "client")
    val querySeverities: List<String> = listOf("Verbose", "Debug", "Information", "Warning", "Error", "Critical", "Fatal")
    val clientReportSeverities: List<String> = listOf("Warning", "Error", "Critical", "Fatal")
}

data class DiagnosticSearchFilter(
    val source: String = "all",
    val severity: String? = null,
    val module: String? = null,
    val correlationId: String? = null,
    val operationId: String? = null,
    val deviceId: String? = null,
    val search: String? = null,
    val from: OffsetDateTime? = null,
    val to: OffsetDateTime? = null,
    val page: Int = 1,
    val pageSize: Int = DiagnosticFiltersConfig.DEFAULT_PAGE_SIZE,
)

@Singleton
class DiagnosticsRepository @Inject constructor(
    private val apiProvider: MuhaasibApiProvider,
    private val clock: ClockProvider,
    @IoDispatcher private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) {
    suspend fun searchLogs(
        filter: DiagnosticSearchFilter,
        expectedGeneration: Long? = null,
    ): AppResult<DiagnosticLogsPageDto> = withContext(ioDispatcher) {
        val safePage = filter.page.coerceAtLeast(1)
        val safePageSize = filter.pageSize.coerceIn(1, DiagnosticFiltersConfig.MAX_PAGE_SIZE)
        if (safePage.toLong() * safePageSize > DiagnosticFiltersConfig.MAX_WINDOW_ENTRIES) {
            return@withContext AppResult.Failure(
                ApiError("diagnostic_window_exceeded", "Requested page exceeds the 5,000-entry window. Narrow the filters."),
            )
        }
        if (filter.from != null && filter.to != null && filter.from.isAfter(filter.to)) {
            return@withContext AppResult.Failure(
                ApiError("invalid_date_range", "'From' timestamp must be before or equal to 'To' timestamp."),
            )
        }
        safeApiCall {
            apiProvider.diagnosticsApi(expectedGeneration = expectedGeneration).diagnosticsSearchLogs(
                correlationId = filter.correlationId.cleanOrNull(128),
                operationId = filter.operationId.cleanOrNull(128),
                deviceId = filter.deviceId.cleanOrNull(128),
                userId = null,
                module = filter.module.cleanOrNull(64),
                severity = filter.severity.cleanOrNull(32),
                source = filter.source.cleanOrNull(16) ?: "all",
                from = filter.from,
                to = filter.to,
                search = filter.search.cleanOrNull(200),
                page = safePage,
                pageSize = safePageSize,
            )
        }
    }

    suspend fun exportBundle(
        filter: DiagnosticSearchFilter,
        limit: Int = DiagnosticFiltersConfig.DEFAULT_EXPORT_LIMIT,
        expectedGeneration: Long? = null,
    ): AppResult<ExportFilePayload> = withContext(ioDispatcher) {
        val safeLimit = limit.coerceIn(1, DiagnosticFiltersConfig.MAX_EXPORT_LIMIT)
        if (filter.from != null && filter.to != null && filter.from.isAfter(filter.to)) {
            return@withContext AppResult.Failure(
                ApiError("invalid_date_range", "'From' timestamp must be before or equal to 'To' timestamp."),
            )
        }
        try {
            val response = apiProvider.diagnosticsApi(
                expectedGeneration = expectedGeneration,
                maxResponseBytes = ExportFileSanitizer.MAX_EXPORT_BYTES,
            ).diagnosticsExportBundle(
                correlationId = filter.correlationId.cleanOrNull(128),
                operationId = filter.operationId.cleanOrNull(128),
                deviceId = filter.deviceId.cleanOrNull(128),
                userId = null,
                module = filter.module.cleanOrNull(64),
                severity = filter.severity.cleanOrNull(32),
                source = filter.source.cleanOrNull(16) ?: "all",
                from = filter.from,
                to = filter.to,
                search = filter.search.cleanOrNull(200),
                limit = safeLimit,
            )
            if (response.isSuccessful) {
                val bytes = response.body()?.use { it.bytes() } ?: ByteArray(0)
                if (bytes.isEmpty()) {
                    return@withContext AppResult.Failure(
                        ApiError("empty_response", "Server returned an empty diagnostics bundle."),
                    )
                }
                val fileName = ExportFileSanitizer.extractFileName(
                    contentDisposition = response.headers()["Content-Disposition"],
                    fallbackFileName = "muhaasib-diagnostics.json",
                )
                AppResult.Success(
                    ExportFilePayload(
                        fileName = fileName,
                        mimeType = "application/json",
                        bytes = bytes,
                    ),
                )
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

    suspend fun uploadClientErrorReport(
        severity: String,
        category: String,
        module: String,
        message: String,
        action: String? = null,
        errorCode: String? = null,
        correlationId: String? = null,
        operationId: String? = null,
        branchId: String? = null,
        pinBranchHeader: Boolean = false,
        occurredAt: OffsetDateTime? = null,
        idempotencyKey: String = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
    ): AppResult<UploadClientDiagnosticsResult> = withContext(ioDispatcher) {
        val cleanSeverity = severity.trim().ifBlank { "Error" }
        if (cleanSeverity !in DiagnosticFiltersConfig.clientReportSeverities) {
            return@withContext AppResult.Failure(
                ApiError("invalid_diagnostic_severity", "Severity must be Warning, Error, Critical, or Fatal."),
            )
        }
        val cleanCategory = LogSanitizer.redact(category.trim()).replace("\u0000", "").take(64)
        val cleanModule = LogSanitizer.redact(module.trim()).replace("\u0000", "").take(64)
        val cleanMessage = LogSanitizer.redact(message.trim()).replace("\u0000", "").take(2000)
        if (cleanCategory.isEmpty() || cleanModule.isEmpty() || cleanMessage.isEmpty()) {
            return@withContext AppResult.Failure(
                ApiError("diagnostic_fields_required", "Category, module, and message are required."),
            )
        }
        val reportTimestamp = occurredAt ?: Instant.ofEpochMilli(clock.nowEpochMs()).atOffset(ZoneOffset.UTC)
        val item = ClientDiagnosticReportItem(
            severity = cleanSeverity,
            category = cleanCategory,
            module = cleanModule,
            message = cleanMessage,
            occurredAt = reportTimestamp,
            action = action.cleanRedactedOrNull(128),
            appVersion = "${BuildConfig.VERSION_NAME} (${BuildConfig.VERSION_CODE})",
            errorCode = errorCode.cleanRedactedOrNull(128),
            operationId = operationId.cleanRedactedOrNull(128),
            correlationId = correlationId.cleanRedactedOrNull(64),
            branchId = branchId?.trim()?.takeIf { it.isNotEmpty() },
        )
        safeApiCall {
            apiProvider.diagnosticsApi(
                expectedGeneration = expectedGeneration,
                branchId = branchId,
                pinBranchHeader = pinBranchHeader,
            ).diagnosticsUploadClientErrors(
                uploadClientDiagnosticsCommand = UploadClientDiagnosticsCommand(reports = listOf(item)),
                idempotencyKey = idempotencyKey,
            )
        }
    }

    private fun String?.cleanOrNull(maxLen: Int): String? =
        this?.trim()?.replace("\u0000", "")?.takeIf { it.isNotEmpty() }?.take(maxLen)

    private fun String?.cleanRedactedOrNull(maxLen: Int): String? =
        this?.trim()?.replace("\u0000", "")?.takeIf { it.isNotEmpty() }
            ?.let { LogSanitizer.redact(it).take(maxLen) }
            ?.takeIf { it.isNotEmpty() }

    companion object {
        fun parseIsoDateBound(raw: String, endOfDay: Boolean): OffsetDateTime? {
            val trimmed = raw.trim()
            if (trimmed.isEmpty()) return null
            runCatching { OffsetDateTime.parse(trimmed) }.getOrNull()?.let { return it }
            val date = runCatching { LocalDate.parse(trimmed) }.getOrNull() ?: return null
            return if (endOfDay) {
                // Include full PostgreSQL microsecond precision without rolling over to the next day.
                date.atTime(23, 59, 59, 999_999_000).atOffset(ZoneOffset.ofHoursMinutes(5, 30)).withOffsetSameInstant(ZoneOffset.UTC)
            } else {
                date.atStartOfDay().atOffset(ZoneOffset.ofHoursMinutes(5, 30)).withOffsetSameInstant(ZoneOffset.UTC)
            }
        }
    }
}
