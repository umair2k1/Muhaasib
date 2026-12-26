package com.muhaasib.app.core.network

import com.muhaasib.app.core.security.LogSanitizer
import kotlinx.coroutines.CancellationException
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.jsonObject
import retrofit2.Response
import java.io.IOException

sealed interface AppResult<out T> {
    data class Success<T>(val value: T) : AppResult<T>
    data class Failure(val error: ApiError) : AppResult<Nothing>
}

data class RawDuplicatePhoneMatch(
    val customerId: String,
    val name: String,
    val phone: String?,
    val address: String?,
    val outstandingBalance: String,
)

data class ApiError(
    val code: String,
    val message: String,
    val httpStatus: Int? = null,
    val correlationId: String? = null,
    val deviceId: String? = null,
    val enrollmentStatus: String? = null,
    val isNetworkError: Boolean = false,
    val title: String? = null,
    val traceId: String? = null,
    val requestMethod: String? = null,
    val requestPath: String? = null,
    val exceptionSummary: String? = null,
    val occurredAtUtc: String? = null,
    val rawBody: String? = null,
    val duplicatePhoneMatches: List<RawDuplicatePhoneMatch> = emptyList(),
) {
    fun isDefinitivePreCommitRejection(): Boolean =
        !isNetworkError
            && httpStatus in setOf(400, 404, 422)
            && code != "idempotency_key_reuse"
            && code != "idempotency_in_progress"
}

object ApiProblemParser {

    fun parseHttpError(
        statusCode: Int,
        rawBody: String?,
        correlationIdHeader: String? = null,
        traceIdHeader: String? = null,
        requestMethod: String? = null,
        requestPath: String? = null,
    ): ApiError {
        val occurredAt = java.time.Instant.now().toString()
        if (rawBody.isNullOrBlank()) {
            return ApiError(
                code = defaultCodeForStatus(statusCode),
                message = defaultMessageForStatus(statusCode),
                httpStatus = statusCode,
                correlationId = correlationIdHeader,
                title = defaultMessageForStatus(statusCode),
                traceId = traceIdHeader,
                requestMethod = requestMethod,
                requestPath = requestPath,
                occurredAtUtc = occurredAt,
            )
        }

        val parsed = runCatching { MuhaasibJson.instance.parseToJsonElement(rawBody).jsonObject }.getOrNull()
        if (parsed == null) {
            return ApiError(
                code = defaultCodeForStatus(statusCode),
                message = LogSanitizer.redact(rawBody).take(240),
                httpStatus = statusCode,
                correlationId = correlationIdHeader,
                traceId = traceIdHeader,
                requestMethod = requestMethod,
                requestPath = requestPath,
                occurredAtUtc = occurredAt,
            )
        }

        val code = parsed.stringOrNull("code") ?: defaultCodeForStatus(statusCode)
        val validationDetail = extractValidationSummary(parsed)
        val title = parsed.stringOrNull("title")
            ?: parsed.stringOrNull("message")
            ?: defaultMessageForStatus(statusCode)
        val message = if (validationDetail != null) "$title ($validationDetail)" else title
        val correlationId = parsed.stringOrNull("correlationId") ?: correlationIdHeader
        val traceId = parsed.stringOrNull("traceId") ?: traceIdHeader
        val deviceId = parsed.stringOrNull("deviceId")
        val enrollmentStatus = parsed.stringOrNull("enrollmentStatus")
        // Parse structured duplicate-phone matches from the unredacted JSON before diagnostic
        // redaction so valid UUIDs containing 16-digit card-like segments are never corrupted.
        val duplicateMatches = if (code == "duplicate_customer_phone") {
            extractDuplicatePhoneMatches(parsed)
        } else {
            emptyList()
        }

        return ApiError(
            code = code,
            message = LogSanitizer.redact(message),
            httpStatus = statusCode,
            correlationId = correlationId,
            deviceId = deviceId,
            enrollmentStatus = enrollmentStatus,
            title = LogSanitizer.redact(title),
            traceId = traceId,
            requestMethod = requestMethod,
            requestPath = requestPath,
            occurredAtUtc = occurredAt,
            rawBody = LogSanitizer.redact(rawBody),
            duplicatePhoneMatches = duplicateMatches,
        )
    }

    private fun extractDuplicatePhoneMatches(root: JsonObject): List<RawDuplicatePhoneMatch> {
        val arr = root["matches"] as? JsonArray ?: return emptyList()
        return arr.mapNotNull { elem ->
            val obj = elem as? JsonObject ?: return@mapNotNull null
            val id = obj.stringOrNull("customerId")?.takeIf { it.isNotBlank() } ?: return@mapNotNull null
            val name = obj.stringOrNull("name").orEmpty()
            val phone = obj.stringOrNull("phone")?.takeIf { it.isNotBlank() && it != "null" }
            val address = obj.stringOrNull("address")?.takeIf { it.isNotBlank() && it != "null" }
            val balance = obj.stringOrNull("outstandingBalance") ?: "0"
            RawDuplicatePhoneMatch(
                customerId = id,
                name = name,
                phone = phone,
                address = address,
                outstandingBalance = balance,
            )
        }
    }

    fun fromException(throwable: Throwable): ApiError {
        val occurredAt = java.time.Instant.now().toString()
        val summary = LogSanitizer.redact(
            "${throwable::class.simpleName ?: "Exception"}: ${throwable.message.orEmpty()}",
        ).take(320)
        return when (throwable) {
            is SessionGenerationMismatchException -> ApiError(
                code = "session_retired",
                message = "Session changed before request could be dispatched.",
                exceptionSummary = summary,
                occurredAtUtc = occurredAt,
            )
            is IOException -> ApiError(
                code = "network_unavailable",
                message = "Unable to reach server. Check your internet connection.",
                isNetworkError = true,
                exceptionSummary = summary,
                occurredAtUtc = occurredAt,
            )
            else -> ApiError(
                code = "client_error",
                message = LogSanitizer.redact(throwable.message ?: "Unexpected client error."),
                exceptionSummary = summary,
                occurredAtUtc = occurredAt,
            )
        }
    }

    private fun extractValidationSummary(obj: JsonObject): String? {
        val errorsObj = obj["errors"] as? JsonObject ?: return null
        val messages = errorsObj.entries.flatMap { (field, value) ->
            val items = (value as? JsonArray)?.mapNotNull { (it as? JsonPrimitive)?.contentOrNull }.orEmpty()
            if (items.isEmpty()) emptyList() else listOf("$field: ${items.joinToString(", ")}")
        }
        return messages.takeIf { it.isNotEmpty() }?.joinToString("; ")
    }

    private fun JsonObject.stringOrNull(key: String): String? =
        (this[key] as? JsonPrimitive)?.contentOrNull?.takeIf { it.isNotBlank() }

    private fun defaultCodeForStatus(status: Int): String = when (status) {
        400 -> "bad_request"
        401 -> "unauthenticated"
        403 -> "forbidden"
        404 -> "not_found"
        409 -> "conflict"
        422 -> "unprocessable_entity"
        429 -> "rate_limited"
        else -> "http_$status"
    }

    private fun defaultMessageForStatus(status: Int): String = when (status) {
        401 -> "Session expired or invalid credentials."
        403 -> "You do not have permission for this action."
        404 -> "Requested record was not found."
        409 -> "State conflict occurred. Refresh and try again."
        429 -> "Too many requests. Please wait a moment."
        else -> "Request failed (HTTP $status)."
    }
}

suspend fun <T> safeApiCall(block: suspend () -> Response<T>): AppResult<T> {
    return try {
        val response = block()
        if (response.isSuccessful) {
            val body = response.body()
            if (body != null) {
                AppResult.Success(body)
            } else {
                @Suppress("UNCHECKED_CAST")
                if (response.code() == 204) {
                    AppResult.Success(Unit as T)
                } else {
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
                            occurredAtUtc = java.time.Instant.now().toString(),
                        ),
                    )
                }
            }
        } else {
            val rawReq = response.raw().request
            val rawError = response.errorBody()?.string()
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

/**
 * Executes a Retrofit call whose successful response body is intentionally ignored (e.g. 204 No Content
 * or generated endpoints typed as [okhttp3.ResponseBody] that return empty/204 responses).
 */
suspend fun safeVoidApiCall(block: suspend () -> Response<*>): AppResult<Unit> {
    return try {
        val response = block()
        if (response.isSuccessful) {
            (response.body() as? java.io.Closeable)?.close()
            AppResult.Success(Unit)
        } else {
            val rawReq = response.raw().request
            val rawError = response.errorBody()?.string()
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

/**
 * Executes a Retrofit call returning raw JSON via [okhttp3.ResponseBody] (for OpenAPI endpoints
 * whose backend action omits `[ProducesResponseType]`) and decodes it with [decode].
 */
suspend fun <T> safeJsonResponseCall(
    call: suspend () -> Response<okhttp3.ResponseBody>,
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
                        occurredAtUtc = java.time.Instant.now().toString(),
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

/**
 * Executes a Retrofit call returning binary bytes via [okhttp3.ResponseBody] (e.g. PDF downloads).
 */
suspend fun safeBinaryResponseCall(
    call: suspend () -> Response<okhttp3.ResponseBody>,
): AppResult<ByteArray> {
    return try {
        val response = call()
        if (response.isSuccessful) {
            val bytes = response.body()?.use { it.bytes() } ?: ByteArray(0)
            if (bytes.isEmpty()) {
                val rawReq = response.raw().request
                AppResult.Failure(
                    ApiError(
                        code = "empty_response",
                        message = "Server returned an empty file.",
                        httpStatus = response.code(),
                        correlationId = response.headers()["X-Correlation-ID"],
                        traceId = response.headers()["X-Trace-ID"] ?: response.headers()["traceparent"],
                        requestMethod = rawReq.method,
                        requestPath = rawReq.url.encodedPath,
                        occurredAtUtc = java.time.Instant.now().toString(),
                    ),
                )
            } else {
                AppResult.Success(bytes)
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
