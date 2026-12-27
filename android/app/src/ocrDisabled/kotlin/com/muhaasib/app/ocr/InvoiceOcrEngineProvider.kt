package com.muhaasib.app.ocr

import android.content.Context

/**
 * Fallback binding compiled when `-Pmuhaasib.enableInvoiceOcr=false`.
 * Excludes `:feature-invoice-ocr`, ML Kit Text Recognition, and GenAI completely from the APK.
 */
object InvoiceOcrEngineProvider {
    fun create(@Suppress("UNUSED_PARAMETER") context: Context): InvoiceOcrBridge = DisabledBridge

    private object DisabledBridge : InvoiceOcrBridge {
        override val isModulePresent: Boolean = false

        override suspend fun extractInvoice(
            fileBytes: ByteArray,
            mimeType: String,
            catalogue: List<OcrCatalogueItem>,
            allowAiFallback: Boolean,
        ): OcrExtractionResult {
            throw IllegalStateException("Invoice OCR module is excluded from this build.")
        }

        override suspend fun checkAiEligibility(): OcrAiEligibilityInfo = OcrAiEligibilityInfo(
            moduleCompiledIn = false,
            ramEligible = false,
            availability = "MODULE_DISABLED",
            totalRamGbDisplay = "",
            message = "Invoice OCR module is excluded from this build.",
        )
    }
}
