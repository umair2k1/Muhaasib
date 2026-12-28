package com.muhaasib.app.core.diagnostics

import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.security.LogSanitizer
import java.net.URI
import java.time.Instant

/**
 * Secret-free runtime context attached to copied error diagnostics.
 * Intentionally excludes access tokens, refresh tokens, passwords, PINs, and keys.
 */
data class ErrorDiagnosticContext(
    val screenContext: String? = null,
    val appVersion: String? = null,
    val serverBaseUrl: String? = null,
    val deviceName: String? = null,
    val deviceId: String? = null,
    val activeBranchId: String? = null,
    val activeBranchCode: String? = null,
    val userRole: String? = null,
)

object ErrorDiagnosticFormatter {

    fun formatMarkdown(
        error: ApiError,
        context: ErrorDiagnosticContext = ErrorDiagnosticContext(),
        screenOverride: String? = null,
        fallbackTimestampUtc: String = Instant.now().toString(),
    ): String {
        val timestamp = error.occurredAtUtc?.takeIf { it.isNotBlank() } ?: fallbackTimestampUtc
        val screen = screenOverride?.takeIf { it.isNotBlank() }
            ?: context.screenContext?.takeIf { it.isNotBlank() }
            ?: "Unknown"
        val effectiveDeviceId = error.deviceId?.takeIf { it.isNotBlank() }
            ?: context.deviceId?.takeIf { it.isNotBlank() }

        val lines = mutableListOf<String>()
        lines += "### Muhaasib Android Error Report"
        lines += "- **Timestamp (UTC):** ${clean(timestamp)}"
        lines += "- **Screen / Context:** ${clean(screen)}"
        if (!context.appVersion.isNullOrBlank()) {
            lines += "- **App Version:** ${clean(context.appVersion)}"
        }
        if (!context.serverBaseUrl.isNullOrBlank()) {
            sanitizeServerUrl(context.serverBaseUrl)?.let { sanitized ->
                lines += "- **Server URL:** $sanitized"
            }
        }
        if (!context.deviceName.isNullOrBlank() || !effectiveDeviceId.isNullOrBlank()) {
            val deviceLabel = buildString {
                if (!context.deviceName.isNullOrBlank()) append(clean(context.deviceName, redactCards = false))
                if (!effectiveDeviceId.isNullOrBlank()) {
                    if (isNotEmpty()) append(" ")
                    append("(${clean(effectiveDeviceId, redactCards = false)})")
                }
            }
            lines += "- **Device:** $deviceLabel"
        }
        if (!context.activeBranchId.isNullOrBlank() || !context.activeBranchCode.isNullOrBlank()) {
            val branchLabel = buildString {
                if (!context.activeBranchCode.isNullOrBlank()) append(clean(context.activeBranchCode, redactCards = false))
                if (!context.activeBranchId.isNullOrBlank()) {
                    if (isNotEmpty()) append(" ")
                    append("(${clean(context.activeBranchId, redactCards = false)})")
                }
            }
            lines += "- **Branch:** $branchLabel"
        }
        if (!context.userRole.isNullOrBlank()) {
            lines += "- **User Role:** ${clean(context.userRole)}"
        }
        lines += "- **Error Code:** `${clean(error.code)}`"
        if (error.httpStatus != null) {
            lines += "- **HTTP Status:** ${error.httpStatus}"
        }
        if (!error.title.isNullOrBlank() && error.title != error.message) {
            lines += "- **Title:** ${clean(error.title)}"
        }
        lines += "- **Message:** ${clean(error.message)}"
        if (!error.correlationId.isNullOrBlank()) {
            lines += "- **Correlation ID:** `${clean(error.correlationId, redactCards = false)}`"
        }
        if (!error.traceId.isNullOrBlank()) {
            lines += "- **Trace ID:** `${clean(error.traceId, redactCards = false)}`"
        }
        if (!error.enrollmentStatus.isNullOrBlank()) {
            lines += "- **Enrollment Status:** `${clean(error.enrollmentStatus)}`"
        }
        if (!error.requestMethod.isNullOrBlank() || !error.requestPath.isNullOrBlank()) {
            val method = clean(error.requestMethod ?: "?", redactCards = false)
            val path = clean(error.requestPath ?: "?", redactCards = false)
            lines += "- **Request:** `$method $path`"
        }
        if (error.isNetworkError) {
            lines += "- **Network Error:** true"
        }
        if (!error.exceptionSummary.isNullOrBlank()) {
            lines += "- **Trace / Summary:** `${clean(error.exceptionSummary)}`"
        }

        return lines.joinToString("\n")
    }

    internal fun sanitizeServerUrl(rawUrl: String): String? {
        val trimmed = rawUrl.trim()
        if (trimmed.isEmpty()) return null
        val uri = runCatching { URI(trimmed) }.getOrNull() ?: return null
        val scheme = uri.scheme?.lowercase(java.util.Locale.ROOT) ?: return null
        if (scheme != "http" && scheme != "https") return null
        val host = uri.host?.takeIf { it.isNotBlank() } ?: return null
        val port = if (uri.port != -1) ":${uri.port}" else ""
        val path = uri.rawPath.orEmpty().trimEnd('/')
        return clean("$scheme://$host$port$path", redactCards = false)
    }

    private fun clean(value: String, redactCards: Boolean = true): String =
        LogSanitizer.redact(value, redactCards = redactCards).replace("\r", " ").replace("\n", " ").trim()
}
