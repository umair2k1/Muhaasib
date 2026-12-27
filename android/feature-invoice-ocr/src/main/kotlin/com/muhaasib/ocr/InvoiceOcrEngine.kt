package com.muhaasib.ocr

interface InvoiceOcrEngine {
    val engineName: String
    val engineVersion: String

    suspend fun extractInvoice(
        fileBytes: ByteArray,
        mimeType: String,
        candidates: List<CatalogueCandidate>,
    ): ExtractedInvoiceResult

    suspend fun extractInvoice(
        fileBytes: ByteArray,
        mimeType: String,
        candidates: List<CatalogueCandidate>,
        allowAiFallback: Boolean,
    ): ExtractedInvoiceResult = extractInvoice(fileBytes, mimeType, candidates)

    companion object {
        const val ON_DEVICE_ENGINE_NAME = "mlkit-text-recognition-latin"
        const val ON_DEVICE_AI_ENGINE_NAME = "mlkit_ocr_gemini_nano_npu"
        const val ON_DEVICE_ENGINE_VERSION = "16.0.1"
    }
}
