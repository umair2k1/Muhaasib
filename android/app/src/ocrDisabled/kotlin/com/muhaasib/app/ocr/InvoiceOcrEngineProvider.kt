package com.muhaasib.app.ocr

import android.content.Context

/**
 * Fallback binding compiled when `-Pmuhaasib.enableInvoiceOcr=false`.
 * Excludes `:feature-invoice-ocr` and ML Kit Text Recognition completely from the APK.
 */
object InvoiceOcrEngineProvider {
    fun create(@Suppress("UNUSED_PARAMETER") context: Context): InvoiceOcrBridge = DisabledBridge

    private object DisabledBridge : InvoiceOcrBridge {
        override val isModulePresent: Boolean = false

        override suspend fun extractInvoice(
            fileBytes: ByteArray,
            mimeType: String,
            catalogue: List<OcrCatalogueItem>,
        ): OcrExtractionResult {
            throw IllegalStateException("Invoice OCR module is excluded from this build.")
        }
    }
}
