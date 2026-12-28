package com.muhaasib.app.data.repository

import com.muhaasib.app.api.generated.models.DocumentArchiveVerificationResult
import com.muhaasib.app.api.generated.models.DocumentAttachmentDto
import com.muhaasib.app.api.generated.models.RemoveAttachmentBody
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.ApiProblemParser
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.safeApiCall
import com.muhaasib.app.di.IoDispatcher
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.MultipartBody
import okhttp3.RequestBody.Companion.toRequestBody
import java.security.MessageDigest
import java.util.UUID
import javax.inject.Inject
import javax.inject.Singleton

object DocumentLimits {
    const val MAX_UPLOAD_BYTES: Int = 10 * 1024 * 1024
    const val MAX_REMOVAL_REASON_LENGTH: Int = 500
    val allowedMimeTypes: Set<String> = setOf(
        "image/jpeg",
        "image/png",
        "image/webp",
        "application/pdf",
    )

    private val PNG_SIG = byteArrayOf(0x89.toByte(), 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A)
    private val JPEG_SIG = byteArrayOf(0xFF.toByte(), 0xD8.toByte(), 0xFF.toByte())
    private val PDF_SIG = byteArrayOf(0x25, 0x50, 0x44, 0x46, 0x2D) // "%PDF-"
    private val RIFF_SIG = byteArrayOf(0x52, 0x49, 0x46, 0x46)
    private val WEBP_SIG = byteArrayOf(0x57, 0x45, 0x42, 0x50)

    fun isValidGuid(raw: String): Boolean =
        runCatching { UUID.fromString(raw.trim()) }.isSuccess

    fun inferMimeType(declaredMime: String?, fileName: String): String? {
        val cleaned = declaredMime?.substringBefore(';')?.trim()?.lowercase(java.util.Locale.ROOT)
        if (cleaned in allowedMimeTypes) return cleaned
        return when (fileName.substringAfterLast('.', "").lowercase(java.util.Locale.ROOT)) {
            "jpg", "jpeg" -> "image/jpeg"
            "png" -> "image/png"
            "webp" -> "image/webp"
            "pdf" -> "application/pdf"
            else -> null
        }
    }

    fun matchesMagicBytes(bytes: ByteArray, contentType: String): Boolean = when (contentType.lowercase(java.util.Locale.ROOT)) {
        "image/png" -> startsWith(bytes, PNG_SIG)
        "image/jpeg" -> startsWith(bytes, JPEG_SIG)
        "application/pdf" -> startsWith(bytes, PDF_SIG)
        "image/webp" -> bytes.size >= 12 &&
            startsWith(bytes, RIFF_SIG) &&
            bytes.copyOfRange(8, 12).contentEquals(WEBP_SIG)
        else -> false
    }

    fun computeSha256Hex(bytes: ByteArray): String {
        val digest = MessageDigest.getInstance("SHA-256").digest(bytes)
        val chars = CharArray(digest.size * 2)
        val hex = "0123456789abcdef"
        for (i in digest.indices) {
            val v = digest[i].toInt() and 0xFF
            chars[i * 2] = hex[v ushr 4]
            chars[i * 2 + 1] = hex[v and 0x0F]
        }
        return String(chars)
    }

    private fun startsWith(data: ByteArray, prefix: ByteArray): Boolean {
        if (data.size < prefix.size) return false
        for (i in prefix.indices) {
            if (data[i] != prefix[i]) return false
        }
        return true
    }
}

@Singleton
class DocumentsRepository @Inject constructor(
    private val apiProvider: MuhaasibApiProvider,
    @IoDispatcher private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) {
    suspend fun getById(
        id: String,
        expectedGeneration: Long? = null,
    ): AppResult<DocumentAttachmentDto> = withContext(ioDispatcher) {
        val cleanId = id.trim()
        if (!DocumentLimits.isValidGuid(cleanId)) {
            return@withContext AppResult.Failure(ApiError("invalid_document_id", "Enter a valid document UUID."))
        }
        safeApiCall {
            apiProvider.documentsApi(expectedGeneration = expectedGeneration).documentsGetById(id = cleanId)
        }
    }

    suspend fun downloadContent(
        id: String,
        expectedFileName: String? = null,
        expectedContentType: String? = null,
        expectedSha256: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<ExportFilePayload> = withContext(ioDispatcher) {
        val cleanId = id.trim()
        if (!DocumentLimits.isValidGuid(cleanId)) {
            return@withContext AppResult.Failure(ApiError("invalid_document_id", "Enter a valid document UUID."))
        }
        try {
            val response = apiProvider.documentsApi(
                expectedGeneration = expectedGeneration,
                maxResponseBytes = ExportFileSanitizer.MAX_EXPORT_BYTES,
            ).documentsDownload(id = cleanId)
            if (response.isSuccessful) {
                val bytes = response.body()?.use { it.bytes() } ?: ByteArray(0)
                if (bytes.isEmpty()) {
                    return@withContext AppResult.Failure(
                        ApiError("empty_response", "Server returned an empty document."),
                    )
                }
                val headerSha = response.headers()["X-Content-SHA256"]?.trim()?.lowercase(java.util.Locale.ROOT)
                val actualSha = DocumentLimits.computeSha256Hex(bytes)
                val targetSha = expectedSha256?.trim()?.lowercase(java.util.Locale.ROOT)?.takeIf { it.isNotEmpty() } ?: headerSha
                if (!targetSha.isNullOrBlank() && actualSha != targetSha) {
                    return@withContext AppResult.Failure(
                        ApiError(
                            code = "document_integrity_mismatch",
                            message = "Downloaded document checksum did not match expected SHA-256.",
                        ),
                    )
                }
                val mimeType = response.headers()["Content-Type"]
                    ?.substringBefore(';')
                    ?.trim()
                    ?.takeIf { it.isNotEmpty() }
                    ?: expectedContentType?.takeIf { it.isNotBlank() }
                    ?: "application/octet-stream"
                val fallbackName = expectedFileName?.takeIf { it.isNotBlank() }
                    ?: "document-${cleanId.take(8)}${extensionForMime(mimeType)}"
                val safeName = ExportFileSanitizer.extractFileName(
                    contentDisposition = response.headers()["Content-Disposition"],
                    fallbackFileName = fallbackName,
                )
                AppResult.Success(ExportFilePayload(fileName = safeName, mimeType = mimeType, bytes = bytes))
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

    suspend fun remove(
        id: String,
        reason: String,
        idempotencyKey: String = UUID.randomUUID().toString(),
        branchId: String? = null,
        pinBranchHeader: Boolean = false,
        expectedGeneration: Long? = null,
    ): AppResult<DocumentAttachmentDto> = withContext(ioDispatcher) {
        val cleanId = id.trim()
        val cleanReason = reason.trim()
        if (!DocumentLimits.isValidGuid(cleanId)) {
            return@withContext AppResult.Failure(ApiError("invalid_document_id", "Enter a valid document UUID."))
        }
        if (cleanReason.isEmpty() || cleanReason.length > DocumentLimits.MAX_REMOVAL_REASON_LENGTH) {
            return@withContext AppResult.Failure(
                ApiError("attachment_removal_reason_required", "Provide a removal reason (1–500 characters)."),
            )
        }
        safeApiCall {
            apiProvider.documentsApi(
                expectedGeneration = expectedGeneration,
                branchId = branchId,
                pinBranchHeader = pinBranchHeader,
            ).documentsRemove(
                id = cleanId,
                removeAttachmentBody = RemoveAttachmentBody(reason = cleanReason),
                idempotencyKey = idempotencyKey,
            )
        }
    }

    suspend fun replace(
        id: String,
        fileName: String,
        declaredContentType: String?,
        bytes: ByteArray,
        reason: String,
        idempotencyKey: String = UUID.randomUUID().toString(),
        branchId: String? = null,
        pinBranchHeader: Boolean = false,
        expectedGeneration: Long? = null,
    ): AppResult<DocumentAttachmentDto> = withContext(ioDispatcher) {
        val cleanId = id.trim()
        val cleanReason = reason.trim()
        if (!DocumentLimits.isValidGuid(cleanId)) {
            return@withContext AppResult.Failure(ApiError("invalid_document_id", "Enter a valid document UUID."))
        }
        if (cleanReason.isEmpty() || cleanReason.length > DocumentLimits.MAX_REMOVAL_REASON_LENGTH) {
            return@withContext AppResult.Failure(
                ApiError("attachment_removal_reason_required", "Provide a replacement reason (1–500 characters)."),
            )
        }
        if (bytes.isEmpty()) {
            return@withContext AppResult.Failure(ApiError("attachment_empty", "Selected file is empty."))
        }
        if (bytes.size > DocumentLimits.MAX_UPLOAD_BYTES) {
            return@withContext AppResult.Failure(ApiError("attachment_too_large", "File exceeds the 10 MB limit."))
        }
        val canonicalMime = DocumentLimits.inferMimeType(declaredContentType, fileName)
            ?: return@withContext AppResult.Failure(
                ApiError("attachment_invalid_type", "Only JPEG, PNG, WebP images and PDF documents are allowed."),
            )
        if (!DocumentLimits.matchesMagicBytes(bytes, canonicalMime)) {
            return@withContext AppResult.Failure(
                ApiError("attachment_magic_bytes_mismatch", "File content does not match its declared file type."),
            )
        }
        val safeName = ExportFileSanitizer.sanitizeFileName(fileName, "replacement${extensionForMime(canonicalMime)}")
        val filePart = MultipartBody.Part.createFormData(
            name = "file",
            filename = safeName,
            body = bytes.toRequestBody(canonicalMime.toMediaType()),
        )
        safeApiCall {
            apiProvider.documentsApi(
                expectedGeneration = expectedGeneration,
                branchId = branchId,
                pinBranchHeader = pinBranchHeader,
            ).documentsReplace(
                id = cleanId,
                idempotencyKey = idempotencyKey,
                file = filePart,
                reason = cleanReason,
            )
        }
    }

    suspend fun verifyIntegrity(
        includeRemoved: Boolean = false,
        expectedGeneration: Long? = null,
    ): AppResult<DocumentArchiveVerificationResult> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.documentsApi(expectedGeneration = expectedGeneration)
                .documentsVerifyIntegrity(includeRemoved = includeRemoved)
        }
    }

    private fun extensionForMime(mimeType: String): String = when (mimeType.lowercase(java.util.Locale.ROOT)) {
        "image/jpeg" -> ".jpg"
        "image/png" -> ".png"
        "image/webp" -> ".webp"
        "application/pdf" -> ".pdf"
        else -> ".bin"
    }
}
