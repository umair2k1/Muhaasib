package com.muhaasib.ocr

interface InvoiceOcrEngine {
    val engineName: String
    val engineVersion: String

    suspend fun extractInvoice(
        fileBytes: ByteArray,
        mimeType: String,
        candidates: List<CatalogueCandidate>,
    ): ExtractedInvoiceResult

    companion object {
        const val ON_DEVICE_ENGINE_NAME = "mlkit-text-recognition-latin"
        const val ON_DEVICE_ENGINE_VERSION = "16.0.1"
    }
}
