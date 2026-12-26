package com.muhaasib.app.ocr

import java.math.BigDecimal

data class OcrCatalogueItem(
    val productId: String,
    val productName: String,
    val productVariantId: String? = null,
    val variantName: String? = null,
    val sku: String? = null,
    val barcodes: List<String> = emptyList(),
    val hsnCode: String? = null,
    val gstRate: BigDecimal = BigDecimal.ZERO,
    val purchasePrice: BigDecimal = BigDecimal.ZERO,
    val unitOfMeasure: String = "pcs",
)

data class OcrExtractedLine(
    val lineNumber: Int,
    val rawDescription: String,
    val matchedProductId: String? = null,
    val matchedProductVariantId: String? = null,
    val matchedProductName: String? = null,
    val matchedVariantName: String? = null,
    val matchStatus: String = "UNMATCHED",
    val matchConfidencePercent: Int = 0,
    val isUncertain: Boolean = true,
    val qty: BigDecimal? = null,
    val purchaseRate: BigDecimal? = null,
    val lineDiscount: BigDecimal? = null,
    val hsnCode: String? = null,
    val gstRate: BigDecimal? = null,
    val unit: String? = null,
)

data class OcrExtractionResult(
    val engineName: String,
    val engineVersion: String,
    val onDeviceProcessed: Boolean = true,
    val rawOcrText: String,
    val pageCount: Int,
    val supplierName: String? = null,
    val supplierGstin: String? = null,
    val supplierPhone: String? = null,
    val supplierInvoiceNo: String? = null,
    val purchaseDateIso: String? = null,
    val freight: BigDecimal? = null,
    val purchaseDiscount: BigDecimal? = null,
    val printedBillTotal: BigDecimal? = null,
    val lines: List<OcrExtractedLine> = emptyList(),
)

/**
 * Narrow boundary separating `:app` core flows from the optional removable
 * `:feature-invoice-ocr` Gradle module.
 */
interface InvoiceOcrBridge {
    val isModulePresent: Boolean

    suspend fun extractInvoice(
        fileBytes: ByteArray,
        mimeType: String,
        catalogue: List<OcrCatalogueItem>,
    ): OcrExtractionResult
}
